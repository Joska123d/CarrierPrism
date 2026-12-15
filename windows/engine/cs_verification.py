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
        for slot,row in slot_map(core,snapshot).items():
            if not core.valid_line(row):
                if row.get('conflict'):return None
                continue
            line=(core.selector_digest(row),str(row.get('mcc') or ''),str(row.get('mnc') or ''))
            if not all(line):return None
            lines[slot]=line
        if not lines or len({v[0] for v in lines.values()})!=len(lines):return None
        return owner,lines
    except (AttributeError,TypeError,KeyError,ValueError,core.BuildError):
        return None

@dataclass(frozen=True)
class FollowUp:
    owner: object
    token: str
    reset: bool
    targets: dict

    @staticmethod
    def before(engine):
        return _identity(engine.core,engine.snapshot)

    def verify(self,engine,ready):
        def answer(ok,note):
            return dict(token=self.token,matched=ok,details=note)
        if not ready:
            return answer(False,'Не удалось повторно проверить каталог этой сборки системы.')
        if not self.owner or self.owner!=self.before(engine):
            return answer(False,'Не удалось подтвердить, что устройство, сборка системы и состав SIM остались прежними.')
        if not self.targets:
            return answer(False,'Нет данных о выбранных профилях для сверки.')
        lines=slot_map(engine.core,engine.snapshot)
        matches=True
        details=[]
        for slot,values in sorted(self.targets.items()):
            row=lines.get(slot)
            if slot not in VALID_SLOTS or not row or slot not in self.owner[1] or len(values)!=2:
                return answer(False,'При повторном чтении не найдена выбранная SIM.')
            name,version=_name(values[0]),_version(values[1])
            actual=_profile(row)
            exact=(name,version)==actual
            same=bool(name and version and version!='0' and exact)
            if self.reset and name and version and version!='0' and name==actual[0] and actual[1]:
                same=engine.core.version_tuple(actual[1])>=engine.core.version_tuple(version)
            if not same:matches=False
            current=' '.join(actual).strip() or 'нет данных'
            expected=(name+' '+version).strip() or 'штатный профиль не определён'
            text=_label(slot)+'  ·  '+current
            if not same:text+='  ·  ожидался '+expected
            details.append(text)
        return answer(matches,'\n'.join(details))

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
