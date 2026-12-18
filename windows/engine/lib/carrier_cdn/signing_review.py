"""Public release diagnostics only. Reports are NEVER an authority for verification."""
import hashlib
import plistlib
import re
from .paths import data_root
from .util import (atomic_write_json,read_json,safe_child,board_component,
                   device_component,build_component,version_component)
from .signing_formats import candidate


def _digest(value):
    return hashlib.sha256(value).hexdigest()


def _location(device,board,build):
    return safe_child(data_root(),'Diagnostics','Signatures',
                      f'{device_component(device)}_{board_component(board)}_{build_component(build)}.json')


def _number(value):
    if not isinstance(value,str) or not re.fullmatch(r'[0-9]{1,3}(?:\.[0-9]{1,3}){1,3}',value):
        return ()
    return tuple(map(int,value.split('.')))


def _previous(current,location):
    """Use a report for this exact product and board, never another person's SIM data."""
    history=[]
    version=_number(current['version'])
    if version and location.parent.is_dir():
        prefix=current['product']+'_'+current['board']+'_'
        for path in sorted(location.parent.glob(prefix+'*.json'))[-350:]:
            if path==location:
                continue
            try:
                row=read_json(path,max_bytes=32768)
                if (not isinstance(row,dict) or row.get('product')!=current['product']
                        or row.get('board')!=current['board'] or row.get('schema')!=1
                        or not isinstance(row.get('build'),str)
                        or not re.fullmatch(r'[0-9]{2,3}[A-Z][0-9]{1,5}[a-z]?',row['build'])
                        or row['build']==current['build'] or not _number(row.get('version'))
                        or _number(row['version'])>=version or not row.get('verified')
                        or not isinstance(row.get('key'),str)
                        or not re.fullmatch('[a-f0-9]{64}',row['key'])
                        or not isinstance(row.get('samples'),dict)):
                    continue
                history.append(row)
            except (OSError,ValueError,TypeError,KeyError):
                continue
    if history:
        return max(history,key=lambda r:_number(r['version'])),True
    # Public reference from the 27.3 release survey: both iPad and iPhone.
    # This is a label for comparison only. Never yield a key to the verifier.
    if version>(27,3):
        from tools.build_selector_ipcc import APPLE_PRODUCTION_P384
        from .signing_formats import STANDARD
        return dict(version='27.3',build='24C69',key=_digest(APPLE_PRODUCTION_P384),
                    layout=STANDARD.label,fields=['CBSignature2','CBSignature3'],samples={}),False
    return None,False


def _comparison(current,previous,local):
    if not previous:
        return 'Для сопоставления нужна проверка более ранней версии этой модели.'
    from .os_labels import os_title
    ref=('Сохранённый отчёт' if local else 'Контрольный образец')+' '+os_title(
        current.get('product',''),previous['build'],previous['version'])
    lines=[]
    if current['fields']!=previous.get('fields'):
        lines.append('Изменился набор полей подписи.')
    if current['verified']:
        if current['layout']!=previous.get('layout'):
            lines.append('Изменился формат подписи.')
        lines.append('Ключ совпадает.' if previous.get('key')==current['key'] else 'Ключ изменился.')
    else:
        lines.append('Смена ключа не подтверждена.')
    matches=[(previous['samples'][k],s) for k,s in current['samples'].items()
             if isinstance(previous['samples'].get(k),dict)]
    if matches:
        modified=sum(a.get('sha256')!=b['sha256'] for a,b in matches)
        lines.append(f'Изменились файлы подписи у {modified} из {len(matches)} профилей.')
    return ref+'. '+' '.join(lines)


def describe(data,samples,result):
    """Persist only bounded, non-identifying public metadata. No file paths or URLs from the feed."""
    from tools.build_selector_ipcc import _verify_group,_trusted_signers,signature_material
    current=dict(schema=1,product=device_component(data['device']),board=board_component(data['hardware']),
                 version=version_component(data['ios']),build=build_component(data['build']),
                 verified=result['state'] in ('ready','rotated','adapted'),
                 state=result['state'],samples={},fields=[],key='',groups=result['groups'],
                 matched=result['matched'],layout='')
    if 'total' in result:
        current['catalog']={k:result[k] for k in ('total','verified','allGroups','fingerprint')}
        current['catalog']['unverified']=result.get('unverified',[])[:60]
    layout=candidate([f for _,f in samples])
    fields=set()
    keys=set()
    for name,files in samples:
        raw=files.get('signatures/common.plist',b'')
        record=dict(sha256=_digest(raw),bytes=len(raw),values={})
        try:
            doc=plistlib.loads(raw)
            for k,value in doc.items():
                if re.fullmatch(r'CBSignature[0-9]{0,3}',k):
                    record['values'][k]=len(value) if isinstance(value,bytes) else 0
                    fields.add(k)
        except (ValueError,TypeError,OverflowError,AttributeError,plistlib.InvalidFileException):
            pass
        current['samples'][name.removesuffix('.bundle')]=record
        if current['verified'] and layout:
            _,sig,digest=signature_material(files,layout=layout)[0]
            keys.add(_digest(_verify_group(_trusted_signers(files),sig,digest)))
    current['fields']=sorted(fields)
    if current['verified'] and layout:
        current['layout']=layout.label
        if len(keys)==1:
            current['key']=keys.pop()
    location=_location(current['product'],current['board'],current['build'])
    previous,local=_previous(current,location)
    comparison=_comparison(current,previous,local)
    current['comparison']=comparison
    saved=False
    try:
        # Preserve the last successful report if a transient error or a
        # corrupted sample appears. Never promote a report to trusted data.
        if current['verified'] or not location.exists():
            atomic_write_json(location,current)
            saved=True
        else:
            issue=location.with_suffix('.issue.json')
            atomic_write_json(issue,current)
            location=issue
            saved=True
    except (OSError,ValueError):
        pass
    return dict(layout=current['layout'],fields=' · '.join(current['fields']),
                key=current['key'],comparison=comparison,report=location.name if saved else '',
                samples=[name+' · '+(', '.join(k+' ('+str(n)+' Б)' for k,n in item['values'].items())
                                      or 'другой формат')
                         for name,item in current['samples'].items()])
