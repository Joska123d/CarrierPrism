"""Untrusted ZIP exports. Read-only unless verified and explicitly imported.

The receipt proves nothing. Promotion requires a live comparison of *all*
members to a fresh, authenticated image AND a supported, valid signature on
each promoted bundle. No ZIP path is ever passed to the installer.
"""
import hashlib
import json
import os
import re
from pathlib import Path
import tempfile
import uuid
import zipfile

from . import probe, reference
from .discovery import Discovery
from .download_retry import check_read
from .errors import IntegrityError
from .paths import data_root, ensure_private_dir
from storage_safety import PROFILE_COUNT, PROFILE_TOTAL, PROFILE_FILE
from .util import (board_component, bundle_component, build_component, device_component,
                   require, safe_child, version_component)

LIMIT = 384 << 20


def _members(name, files):
    root='Originals/'+bundle_component(name).removesuffix('.bundle')+'/'
    seen=set()
    for path in sorted(files):
        pieces=path.split('/')
        require(all(p not in ('','.','..') and not p.endswith((' ','.'))
                    and not getattr(os.path,'isreserved',lambda s:False)(p)
                    and ':' not in p and '\\' not in p and p.isprintable()
                    for p in pieces) and path.casefold() not in seen,
                'Неоднозначное имя файла в архиве.')
        seen.add(path.casefold())
        yield root+path,files[path]


def _read(image,name,meta):
    files=image.reference_files(name)
    probe._verify_identity(files,meta)
    require(0<len(files)<=PROFILE_COUNT and all(len(v)<=PROFILE_FILE for v in files.values())
            and sum(len(v) for v in files.values())<=PROFILE_TOTAL,'Недопустимый размер профиля.')
    return files


def _compare(first,second):
    if first.keys()!=second.keys() or any(first[k]!=v for k,v in second.items()):
        raise IntegrityError('Состав или содержимое профилей не совпадает. Архив не сохранён.')


def save(data,names,notify,*,automatic=False):
    device=device_component(data['device'])
    hardware=board_component(data['hardware'])
    version=version_component(data['ios'])
    build=build_component(data['build'])
    require(0<len(names)<=2500 and len({n.casefold() for n in names})==len(names)
            and all(bundle_component(n) in data['profiles'] for n in names),
            'Проверьте выбор профилей.')
    url=data.get('source_url','')
    identity=(url,device,hardware,version,build)
    require(reference._official(url,device,build,version) and
            Discovery().find(device,build,version,offline=True).get('urls')==[url],
            'Эта сборка пока недоступна на сервере Apple.')
    report=probe.refresh(data)
    unsupported=report['state'] in ('format','unconfirmed')
    partial=set(names).issubset(report.get('unverifiedBundles',[]))
    require((unsupported or (not automatic and (report['state']=='invalid' or partial)))
            and (not automatic or (len(names)<=12 and report.get('total')==len(data['profiles']))),
            'Проверка этой сборки изменилась. Откройте каталог заново.')
    count=len(names)
    label=names[0].removesuffix('.bundle') if count==1 else str(count)
    root=ensure_private_dir(safe_child(data_root(),'Originals'))
    if automatic:
        # Keep a single copy per selection. Recheck an existing archive online,
        # never trust its receipt and never silently replace a modified file.
        group=hashlib.sha256(json.dumps(sorted(names)).encode()).hexdigest()[:20]
        dest=safe_child(root,f'{device}_{build}_auto_{group}.zip')
        if dest.exists():
            intent=(device,build,hardware,version,url,sorted(names))
            recheck(dest.name,{device:hardware},notify,intent=intent)
            return dict(count=count,filename=dest.name,reused=True)
    else:
        dest=safe_child(root,f'{device}_{build}_{label}_{uuid.uuid4().hex[:12]}.zip')
    meta=dict(source=url,product=device,hardware=hardware,build=build,version=version,
              verification='Repeated direct Apple HTTPS source comparison only',
              signatureVerified=False,installable=False,contents={})
    check_read('Сверяем файлы с Apple. Для добавления в кеш потребуется подтвердить подписи.')
    handle,path=tempfile.mkstemp(suffix='.part',dir=root)
    try:
        size=0
        with os.fdopen(handle,'wb') as stream,zipfile.ZipFile(stream,'w') as archive:
            with reference._archive(*identity) as image:
                for i,name in enumerate(names):
                    check_read()
                    notify(i,2*count,'Получаем оригинал · '+name.removesuffix('.bundle'))
                    files=_read(image,name,data['profiles'][name])
                    size+=sum(len(value) for value in files.values())
                    require(size<=LIMIT,'Архив слишком большой. Отметьте меньше пакетов.')
                    for member,value in _members(name,files):
                        archive.writestr(member,value)
                        meta['contents'][member]=hashlib.sha256(value).hexdigest()
            receipt=json.dumps(meta,sort_keys=True,indent=2)
            require(len(meta['contents'])<=32768 and len(receipt)<=12<<20,'Разделите подборку на несколько архивов.')
            archive.writestr('Verification.json',receipt)
        # Separate connection and reader. Compare the bytes read back from disk.
        with zipfile.ZipFile(path) as archive,reference._archive(*identity) as image:
            reread,ordered=_read_manifest(archive)
            require(reread==meta and ordered==sorted(names),'Архив на диске изменился.')
            require(len(archive.infolist())==1+len(meta['contents']) and
                    set(archive.namelist())==set(meta['contents'])|{'Verification.json'}
                    and json.loads(archive.read('Verification.json'))==meta,'Архив на диске изменился.')
            for i,name in enumerate(names):
                check_read()
                notify(count+i,2*count,'Повторная сверка с Apple · '+name.removesuffix('.bundle'))
                files=_read(image,name,data['profiles'][name])
                expected=dict(_members(name,files))
                prefix='Originals/'+name.removesuffix('.bundle')+'/'
                saved={k:archive.read(k) for k in meta['contents'] if k.startswith(prefix)}
                _compare(saved,expected)
                from .origin import witness
                witness(device,build,hardware,name,files)
                require(all(hashlib.sha256(value).hexdigest()==meta['contents'][k]
                            for k,value in saved.items()),'Изменилось содержимое архива.')
        check_read()
        require(safe_child(root,dest.name)==dest and not dest.exists(),'Файл уже существует.')
        os.rename(path,dest)
    finally:
        Path(path).unlink(missing_ok=True)
    return dict(count=count,filename=dest.name)


def _read_manifest(archive):
    """Treat the ZIP and every field of its receipt as untrusted input.

    Never extract files. Only read an uncompressed, bounded archive generated
    by this tool. No metadata in Verification.json is a signature or key.
    """
    entries=archive.infolist()
    require(1<len(entries)<=32769 and
            len(entries)==len({e.filename.casefold() for e in entries}) and
            sum(e.file_size for e in entries)<=LIMIT+(12<<20) and
            all(e.compress_type==zipfile.ZIP_STORED and e.file_size==e.compress_size
                and 0<=e.file_size<=12<<20 and not e.is_dir() and not e.flag_bits&1
                and not e.extra and e.filename==e.orig_filename for e in entries),
            'Архив повреждён или имеет другой формат.')
    require('Verification.json' in archive.namelist(),'В архиве отсутствует описание оригиналов.')
    raw=archive.read('Verification.json')
    doc=json.loads(raw)
    require(isinstance(doc,dict) and set(doc)=={'source','product','hardware','version','build',
            'verification','signatureVerified','installable','contents'}
            and doc['signatureVerified'] is False and doc['installable'] is False and
            doc['verification']=='Repeated direct Apple HTTPS source comparison only'
            and all(isinstance(doc[k],str) and 0<len(doc[k])<460 for k in
                    ('source','product','hardware','version','build'))
            and isinstance(doc['contents'],dict) and
            set(archive.namelist())==set(doc['contents'])|{'Verification.json'} and
            raw==json.dumps(doc,sort_keys=True,indent=2).encode(),
            'Изменилось описание архива.')
    names=set()
    for path,value in doc['contents'].items():
        parts=path.split('/')
        require(len(parts)>=3 and parts[0]=='Originals' and
                isinstance(value,str) and re.fullmatch('[a-f0-9]{64}',value),
                'Проверьте состав архива.')
        names.add(bundle_component(parts[1]+'.bundle'))
    require(0<len(names)<=2500,'Проверьте число пакетов в архиве.')
    return doc,sorted(names)


def _publish(provider,archive,doc,index,approved,notify):
    """Use only the file names confirmed by the Apple image, never extractall."""
    from . import origin
    from .cache import validate_bundle
    from tools.build_selector_ipcc import verify_apple_signatures
    device,board,version,build,url=probe._identity(index)
    expected=probe._report_key(index)
    check_read()
    local=provider.ensure_index(device,build,version,board+'AP')
    require(local and probe._report_key(local)==expected,
            'Каталог этой сборки отличается от оригинала. Обновите каталог.')
    # The entire archive has already passed comparison. A second bounded
    # read just before each atomic write protects against changes on disk.
    for i,(name,paths,proof) in enumerate(approved):
        check_read()
        notify(i,len(approved),'Сохраняем в кеш · '+name.removesuffix('.bundle'))
        meta=index['profiles'][name]
        files={}
        for path,member in paths:
            check_read()
            body=archive.read(member)
            require(hashlib.sha256(body).hexdigest()==doc['contents'][member],
                    'Содержимое архива изменилось после проверки.')
            files[path]=body
        require(reference.fingerprint(files)==proof==origin.expected(device,build,board,name),
                'Профиль не совпадает с проверенным оригиналом.')
        probe._verify_identity(files,meta)
        verify_apple_signatures(files)
        with tempfile.TemporaryDirectory(prefix='cp-verified-') as tmp:
            package=safe_child(Path(tmp),name)
            for path,body in files.items():
                dest=safe_child(package,*path.split('/'))
                dest.parent.mkdir(parents=True,exist_ok=True)
                with dest.open('xb') as f:
                    f.write(body)
            validate_bundle(package,meta['identifier'],meta['version'])
            current=provider.index_for(device,build,board)
            require(current and probe._report_key(current)==expected,
                    'Каталог изменился во время проверки.')
            check_read()
            provider.cache.put(package,device,build,meta['version'],name,meta['identifier'],url,hardware=board)
            provider.cache.get(device,build,meta['version'],name,meta['identifier'],hardware=board)


def recheck(filename,models,notify,*,intent=None,provider=None,stamp=None):
    """Rescan the signed Apple image. Only an explicit second call may import."""
    require((provider is None and stamp is None) or
            (provider is not None and not provider.offline and provider.bundle_root is None and
             intent is None and isinstance(stamp,str) and re.fullmatch('[0-9a-f]{64}',stamp)),
            'Сначала сверьте архив с Apple.')
    from . import origin
    from tools.build_selector_ipcc import verify_apple_signatures, BuildError
    require(isinstance(filename,str) and 0<len(filename)<235 and
            re.fullmatch(r'[A-Za-z0-9_.+,()-]+\.zip',filename),
            'Выберите архив в папке Data/Originals.')
    path=safe_child(data_root(),'Originals',filename)
    require(path.is_file() and 0<path.stat().st_size<=LIMIT+(20<<20),
            'Проверьте файл архива.')
    try:
        with zipfile.ZipFile(path) as archive:
            doc,names=_read_manifest(archive)
            device=device_component(doc['product'])
            board=board_component(doc['hardware'])
            build=build_component(doc['build'])
            version=version_component(doc['version'])
            url=doc['source']
            if intent is not None:
                require(intent==(device,build,board,version,url,names),'Архив содержит другую подборку.')
            require(device in models and board_component(models[device])==board
                    and reference._official(url,device,build,version),
                    'Проверьте модель и сборку архива.')
            # The archive cannot choose a network location. Re-resolve the model
            # from our independent directory and check Apple's own manifest.
            record=Discovery().find(device,build,version,offline=intent is not None)
            require(record.get('urls')==[url],'Невозможно сопоставить сборку архива с каталогом Apple.')
            count=signed=0
            approved=[]
            with reference._archive(record['urls'][0],device,board+'AP',version,build) as image:
                index=image.index()
                require(probe._identity(index)==(device,board,version,build,url),
                        'Данные прошивки и архива не совпадают.')
                # A later attempt can now succeed if the two independent
                # reference images became available after the export.
                review=probe.assess(image,index,authenticated=True) if intent is None else {}
                usable=review.get('state') in ('ready','rotated','adapted') and (
                    review.get('total')==len(index['profiles']) and review.get('verified',0)>0)
                rejected=set(review.get('unverifiedBundles',()))
                for i,name in enumerate(names):
                    check_read()
                    notify(i,len(names),'Сравниваем с Apple · '+name.removesuffix('.bundle'))
                    require(name in index['profiles'],'В прошивке нет этого пакета.')
                    raw=_read(image,name,index['profiles'][name])
                    proof=origin.witness(device,build,board,name,raw)
                    members=dict(_members(name,raw))
                    for key,body in members.items():
                        require(key in doc['contents'] and
                                hashlib.sha256(body).hexdigest()==doc['contents'][key]
                                and archive.read(key)==body,
                                'Архив отличается от оригинала Apple. Не используйте эту копию.')
                        count+=1
                    try:
                        verify_apple_signatures(raw)
                    except (BuildError,ValueError,TypeError):
                        pass
                    else:
                        signed+=1
                        if usable and name not in rejected:
                            # Only canonical, bounded names from the authenticated
                            # Apple image. Do not materialise arbitrary ZIP paths.
                            paths=tuple(zip(sorted(raw),members,strict=True))
                            approved.append((name,paths,proof))
            require(count==len(doc['contents']),'В архиве найдены посторонние файлы.')
            check_read()
            def label(name):
                return index['profiles'][name]['identifier'].removeprefix('com.apple.')+' '+index['profiles'][name]['version']
            allowed_names={name for name,_,_ in approved}
            labels=[label(name) for name,_,_ in approved]
            excluded=[label(name) for name in names if name not in allowed_names]
            # This digest only binds a user's selection between two independent
            # checks. It is never a trust anchor or an alternative signature.
            selection=hashlib.sha256(json.dumps([filename,doc,labels],sort_keys=True).encode()).hexdigest() if labels else ''
            if provider is not None:
                require(approved and stamp==selection,
                        'Архив или результат проверки изменился. Повторите сверку.')
                _publish(provider,archive,doc,index,approved,notify)
            return dict(count=len(names),files=count,filename=filename,signed=signed,
                        state=review.get('state','pending'),approved=labels,stamp=selection,excluded=excluded,
                        target=dict(product=device,hardware=models[device],build=build,version=version))
    except (zipfile.BadZipFile,zipfile.LargeZipFile,UnicodeError,json.JSONDecodeError,
            RecursionError,NotImplementedError,OverflowError) as e:
        raise IntegrityError('Архив повреждён. Получите оригинал повторно.') from e
