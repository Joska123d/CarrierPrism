"""Read-only inventory of local return files. No install choices, paths or permissions."""
from carrier_cdn.download_retry import check_read
from cs_verification import _profile, _known
from gui_backend import eligible_for_target, slot_map


def _fact(status, source=None):
    if source is None:
        return dict(state=status)
    pair=_profile(source)
    if not _known(pair):
        return dict(state='general')
    return dict(state=status,name=pair[0],version=pair[1])


def _package(engine, line, receipt, tablet):
    c=engine.core
    original=receipt['original']
    # Tablet restore requires a fresh exact build match, never a prepared
    # iPhone-style backup alone. Don't fetch files to fill a missing copy.
    if not tablet:
        found=c.cached_rollback_package(line,original)
        if found:
            donor=found[0]
            return _fact('prepared',dict(bundle_identifier=donor['identifier'],bundle_version=donor['version']))
        if 'rollback' in receipt:
            return _fact('unconfirmed')
    sources=set()
    for row in engine.rows:
        if row.get('identifier')!=original['bundle_identifier'] or row.get('version')!=original['bundle_version']:
            continue
        if not eligible_for_target(c,line,row):
            continue
        if row.get('cdn'):
            sources.add('listed')
        elif not tablet:
            sources.add('included')
    # An index match is not a prepared file. Never infer which copy was
    # installed from the order of the rows or from an identical label.
    if len(sources)>1:
        return _fact('both',original)
    return _fact(next(iter(sources)),original) if sources else _fact('absent')


def _baseline(engine, line, tablet):
    c=engine.core
    unchecked=_fact('unchecked')
    try:
        initial=c._baseline_record(line)
        if initial is None:
            return _fact('missing'),unchecked
        base=_fact('record',initial['original'])
        if base['state']!='record':
            return base,unchecked
        check_read()
        package=_package(engine,line,initial,tablet)
        if initial!=c._baseline_record(line):
            return _fact('changed'),unchecked
        return base,package
    except (OSError,c.BuildError,KeyError,ValueError,TypeError):
        return _fact('unreadable'),unchecked


def _point(engine, line, device):
    c=engine.core
    # Pending has priority. Never present an older one as a usable fallback.
    for pending in (True,False):
        check_read()
        state,data,_=c.inspect_recovery_state(line,pending=pending)
        if state=='absent':
            continue
        if state!='valid':
            return _fact(state)
        if c.recovery_owner(data)[0]=='legacy':
            return _fact('legacy')
        if not engine._recovery_belongs_to_device(c,data,device):
            return _fact('other')
        return _fact('draft' if pending else 'stored',
                     dict(bundle_identifier=data['identifier'],bundle_version=data['version']))
    return _fact('absent')


def inventory(engine, allowed):
    """Report only observations under the device lock. Never build a write plan."""
    c=engine.core
    with c.device_operation_lock():
        device=engine._checked_snapshot()
        tablet=device['product'].startswith('iPad')
        mapped=slot_map(c,device)
        if not allowed or not set(allowed)<=mapped.keys():
            raise c.BuildError('Состав SIM изменился. Обновите сведения об устройстве.')
        result={}
        for slot in sorted(allowed):
            check_read()
            line=mapped[slot]
            if not c.valid_line(line):
                raise c.BuildError('Сведения о SIM изменились. Повторите чтение по USB.')
            baseline,package=_baseline(engine,line,tablet)
            point=_fact('tablet') if tablet else _point(engine,line,device)
            result[slot]=dict(baseline=baseline,package=package,point=point)
        return dict(lines=result)
