"""Volatile proof for the *next* read only. Never publish or persist a device/SIM identifier.
Does not authorize a transfer, alter receipts or make inferences about radio services."""
import re
from contextlib import contextmanager
from dataclasses import dataclass
import device_reconnect as reconnect
from gui_backend import slot_map, firmware_identity
from tools.read_phone_carrier_state import network_key

@contextmanager
def device_session(core):
    """Serialize phone sessions even when two portable copies use separate Data folders.

    Keep the upstream per-state lock too. This mutex spans a Windows login session,
    contains no device identity and never blocks ordinary local catalog operations.
    """
    from storage_safety import session_mutex
    with session_mutex(r'Local\CarrierSelector.Portable.Usb') as status:
        if status=='abandoned':
            raise core.BuildError('Другая копия программы завершилась во время операции. Обновите данные устройства.')
        if status=='busy':
            raise core.BuildError('С устройством уже работает другая копия CarrierPrism или CarrierSelector. Дождитесь окончания операции.')
        if status!='ok':
            raise core.BuildError('Не удалось проверить доступ к устройству. Обновите подключение.')
        yield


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
        if not owner:return None
        lines={}
        profiles={}
        cards=set()
        for slot,row in slot_map(core,snapshot).items():
            if not core.valid_line(row):
                if row.get('conflict') or row.get('imsi') or row.get('iccid'):return None
                continue
            if any(k in row and row[k] != snapshot.get(k)
                   for k in ('udid','product','hardware','version','build')):
                return None
            if row['iccid'] in cards:return None
            cards.add(row['iccid'])
            line=(core.selector_digest(row),str(row.get('mcc') or ''),str(row.get('mnc') or ''),network_key(row))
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


@contextmanager
def protect_selection(engine, chosen, request):
    """Stop when any SIM is replaced or an unselected profile changes.

    The core separately checks each target's expected current profile. A
    selected line may already be changing during a two-stage rollback.
    """
    core = engine.core
    before = _identity(core, engine.snapshot)
    approved = frozenset(chosen)
    if not before or not approved or not approved.issubset(before[1]):
        raise core.BuildError("Не удалось подтвердить выбранные SIM. Обновите данные устройства.")
    def check(now, slots, targets, reset):
        # A profile already active at preparation time is omitted from the
        # confirmation. From then on its line is a companion too.
        confirmed = frozenset(request.targets) if request.confirmed else frozenset()
        if (not slots or len(set(slots)) != len(slots)
                or not approved.issuperset(confirmed) or not confirmed.issuperset(slots)):
            raise core.BuildError("В плане изменилась выбранная SIM. Обновите данные устройства.")
        if targets is not None:
            action = request.planned_action
            if (reset and action not in ('RESET','ROLLBACK')) or (not reset and action == 'RESET'):
                raise core.BuildError("Действие с SIM не соответствует подтверждению.")
            # A rollback can have a preliminary reset to a native profile.
            # Its final transfer is always bound to the exact approved pair.
            if not (reset and action == 'ROLLBACK'):
                if set(targets) != set(slots) or any(targets[s] != request.targets[s] for s in slots):
                    raise core.BuildError("Пакет для SIM отличается от показанного при подтверждении. Проверьте план.")
        observed = _identity(core, now)
        if not observed or observed[:2] != before[:2]:
            raise core.BuildError("Устройство или состав SIM изменились. Обновите данные устройства.")
        if any(before[2][slot] != observed[2][slot] for slot in before[1].keys() - confirmed):
            raise core.BuildError("Изменился профиль SIM вне плана. Обновите данные и проверьте обе линии.")

    def mark():
        request.transfer_attempted=True

    with reconnect.only_device(before[0][0]), reconnect.watch_selection(check, mark):
        if getattr(request, 'transfer_attempted', None) is None:
            request.transfer_attempted=False
        yield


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
