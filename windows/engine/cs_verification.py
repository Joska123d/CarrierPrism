"""Volatile proof for the *next* read only. Never publish or persist a device/SIM identifier.
Does not authorize a transfer, alter receipts or make inferences about radio services."""
import re
import os
from contextlib import contextmanager
from dataclasses import dataclass
from gui_backend import slot_map, firmware_identity

@contextmanager
def device_session(core):
    """Serialize phone sessions even when two portable copies use separate Data folders.

    Keep the upstream per-state lock too. This mutex spans a Windows login session,
    contains no device identity and never blocks ordinary local catalog operations.
    """
    if os.name!='nt':
        yield
        return
    import ctypes
    from ctypes import wintypes as w
    k=ctypes.WinDLL('kernel32',use_last_error=True)
    create=k.CreateMutexW
    create.argtypes=(w.LPVOID,w.BOOL,w.LPCWSTR)
    create.restype=w.HANDLE
    wait=k.WaitForSingleObject
    wait.argtypes=(w.HANDLE,w.DWORD)
    wait.restype=w.DWORD
    release=k.ReleaseMutex
    close=k.CloseHandle
    for func in (release,close):
        func.argtypes=(w.HANDLE,)
        func.restype=w.BOOL
    handle=create(None,False,r'Local\CarrierSelector.Portable.Usb')
    if not handle:
        raise core.BuildError('Не удалось получить исключительный доступ к устройству. Повторите подключение.')
    acquired=False
    try:
        outcome=wait(handle,0)
        acquired=outcome in (0,0x80)
        if outcome==0x80:
            raise core.BuildError('Другая копия программы завершилась во время операции. Обновите данные устройства.')
        if outcome==0x102:
            raise core.BuildError('С устройством уже работает другая копия CarrierPrism или CarrierSelector. Дождитесь окончания операции и обновите данные.')
        if not acquired:
            raise core.BuildError('Не удалось проверить доступ к устройству. Обновите подключение.')
        yield
    finally:
        if acquired:release(handle)
        close(handle)


VALID_SLOTS=('kOne','kTwo')
def _label(slot):
    return 'SIM '+str(1+VALID_SLOTS.index(slot))
def _name(value):
    name=str(value or '').removeprefix('com.apple.')
    return name if re.fullmatch(r'[A-Za-z0-9._+-]{1,140}',name) else ''
def _version(value):
    version=str(value or '')
    return version if re.fullmatch(r'[0-9]{1,6}(?:\.[0-9]{1,6}){0,6}',version) else ''
def _profile(row):
    return _name(row.get('bundle_identifier')),_version(row.get('bundle_version'))
def _identity(core,snapshot):
    if not snapshot:return None
    try:
        owner=firmware_identity(snapshot)
        if not all(owner) or any(t=='None' for t in owner):return None
        lines={}
        profiles={}
        for slot,row in slot_map(core,snapshot).items():
            if not core.valid_line(row):
                if row.get('conflict'):return None
                continue
            line=(core.selector_digest(row),str(row.get('mcc') or ''),str(row.get('mnc') or ''))
            if not all(line):return None
            lines[slot]=line
            profiles[slot]=_profile(row)
        if not lines or len({v[0] for v in lines.values()})!=len(lines):return None
        return owner,lines,profiles
    except (AttributeError,TypeError,KeyError,ValueError,core.BuildError):
        return None

def _known(profile):
    name,version=profile
    return bool(name and name.casefold() not in ('unknown','none','null') and
                version and any(int(part) for part in version.split('.')))


@dataclass(frozen=True,repr=False)
class FollowUp:
    owner: object
    token: str
    reset: bool
    targets: dict

    @staticmethod
    def before(engine):
        return _identity(engine.core,engine.snapshot)

    def verify(self,engine,ready):
        def answer(ok,note,reason=''):
            return dict(token=self.token,matched=ok,details=note,reason=reason)
        if not ready:
            return answer(False,'Не удалось повторно проверить каталог этой сборки системы.','catalog')
        current=self.before(engine)
        if not self.owner or not current or self.owner[:2]!=current[:2]:
            return answer(False,'Не удалось подтвердить, что устройство, сборка системы и состав SIM остались прежними.','identity')
        if not self.targets:
            return answer(False,'Нет данных о выбранных профилях для сверки.','targets')
        if any(slot not in current[1] or not isinstance(pair,(tuple,list)) or len(pair)!=2
               for slot,pair in self.targets.items()):
            return answer(False,'При повторном чтении не найдена выбранная SIM.','identity')
        reason=''
        details=[]
        for slot in sorted(self.targets):
            values=self.targets[slot]
            name,version=_name(values[0]),_version(values[1])
            actual=current[2][slot]
            valid=_known((name,version)) and _known(actual)
            same=valid and (name,version)==actual
            if self.reset and valid and name==actual[0]:
                same=engine.core.version_tuple(actual[1])>=engine.core.version_tuple(version)
            if not same:reason='version'
            seen=' '.join(actual) if _known(actual) else 'нет точных данных'
            expected=(name+' '+version) if _known((name,version)) else 'штатный профиль не определён'
            text=_label(slot)+'  ·  '+seen
            if not same:text+='  ·  ожидался '+expected
            details.append(text)

        # A profile outside the final confirmation can change independently
        # while the phone restarts. Report the observation, not a cause, and
        # do not change another line's receipts, recovery copy or plan.
        for slot in sorted(current[1].keys()-self.targets.keys()):
            old=self.owner[2][slot]
            now=current[2][slot]
            text=_label(slot)+'  ·  вне плана  ·  '
            if not _known(old) or not _known(now):
                reason=reason or 'companion-unknown'
                text+='недостаточно данных для сверки'
            elif old!=now:
                reason=reason or 'companion-changed'
                text+='изменился профиль · '+' '.join(old)+' → '+' '.join(now)
            else:
                text+='без изменений'
            details.append(text)
        return answer(not reason,'\n'.join(details),reason)

def histories(engine,public):
    """Distinguish local evidence from today's USB observation, including a reissued eSIM."""
    c=engine.core
    if not engine.snapshot:return
    owner=c.device_proof(engine.snapshot)
    for slot,line in slot_map(c,engine.snapshot).items():
        ui=public.get(slot)
        if not ui or not ui.get('usable'):continue
        try:
            record=c.load_binding(line)
            if not record:continue
            if record.get('device_proof') and record['device_proof']!=owner:
                note='Запись относится к другому устройству.'
            elif record['status']==c.BINDING_PENDING:
                note='Предыдущая операция не подтверждена.'
            elif record['status']==c.BINDING_UNBOUND:
                note='Ранее программа получила подтверждение сброса.'
            else:
                saved=_profile(record.get('identity') or {})
                if not all(saved):note='Нет точных данных о предыдущей привязке.'
                elif saved==_profile(line):note='Последняя запись совпадает с данными USB.'
                else:note='Ранее записан другой профиль · '+' '.join(saved)+'. Сверьте данные на устройстве.'
        except (ValueError,OSError,AttributeError,KeyError,TypeError,c.BuildError):
            note='Не удалось прочитать запись об этой SIM. Сохраните папку Data.'
        ui['history']=note
