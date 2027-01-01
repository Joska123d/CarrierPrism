"""Fail a package build when a public version or a download URL has drifted."""
from pathlib import Path
import ast
import re
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[1]
def text(rel):return (ROOT/rel).read_text('utf-8-sig')

def check_assignment(source, key, expected, path):
    """Check the active declaration, without importing setup or application code."""
    tree=ast.parse(source,filename=path)
    declared=[node for node in tree.body if isinstance(node,ast.Assign) and len(node.targets)==1
              and isinstance(node.targets[0],ast.Name) and node.targets[0].id==key]
    writes=[node for node in ast.walk(tree) if isinstance(node,ast.Name)
            and node.id==key and not isinstance(node.ctx,ast.Load)]
    if (len(declared)!=1 or len(writes)!=1 or not isinstance(declared[0].value,ast.Constant)
            or declared[0].value.value!=expected):
        raise ValueError(f'{path}: expected a single literal {key} = {expected!r}')


def check_downloads(version):
    """Validate both the displayed links and the preview's permitted targets."""
    import json
    screens=json.loads(text('dev/gallery.json'))
    assert len(screens)==4 and len({row[2].casefold() for row in screens})==4
    assert len({tuple(row[:2]) for row in screens})==4
    for mode,key,name,title,description in screens:
        assert all(re.fullmatch('[a-zA-Z0-9-]+',part) for part in (mode,key,name))
        assert mode in text('qa/Lab.cs') and len(title)>5 and len(description)>24
    project='https://github.com/Joska123d/CarrierPrism'
    preview='dev/preview82.py'
    check_assignment(text(preview),'project',project,preview)
    prefix=f'/releases/download/v{version}/CarrierPrism-{version}-'
    required={prefix+asset for asset in ('Portable-Windows-x64.zip','StartCheck-x64.zip','Guide.html')}
    allowed=required|{prefix+asset for asset in ('Compatibility.html','source-and-tests.zip')}
    post=text('dev/details82.txt')
    announcement=text('dev/post82.txt')
    header='https://4pda.to/forum/index.php?showtopic=1131653&view=findpost&p=146515540'
    release=project+f'/releases/tag/v{version}'
    assert announcement.startswith(f'[size=3][b]CarrierPrism {version} ')
    assert re.findall(r'\[url=([^\]]+)\]([^\[]+)\[/url\]',announcement,re.I)==[
        (header,'Шапка темы'),(release,f'Релиз v{version} на GitHub')]
    assert announcement.lower().count('http')==2 and '/download/' not in announcement.lower()
    assert not re.search(r'\[attachment|/dl/post/|\{\{|\[img',announcement,re.I)
    entries=json.loads(text('app/Assets/Faq.json'))
    assert len(entries)==len({e['Id'] for e in entries})>=20
    assert all(e['QuestionRu'].endswith('?') and e['QuestionEn'].endswith('?') and
               min(len(e['AnswerEn']),len(e['AnswerRu']))>60 for e in entries)
    for copy in (announcement,post,text('dev/readme82.txt')):
        assert 'Ctrl + F1' in copy and 'FAQ' in copy and 'на свой страх и риск' in copy
    assert 'на свой страх и риск' in text('dev/readme82.txt') and 'на свой страх и риск' in post
    n=len(entries)
    answer="ответов" if 11<=n%100<=14 else "ответ" if n%10==1 else "ответа" if 2<=n%10<=4 else "ответов"
    # Check the displayed count and noun together. A substring check would
    # incorrectly accept a stale or ungrammatical inflection.
    assert re.search(rf"\bВсе {n} {answer}\b",announcement)
    assert re.search(rf"\bВсе {n} {answer}\b",text("dev/readme82.txt"))
    assert re.search(rf"\b{n} {answer}\b",post)
    assert all("Обратная связь" in copy for copy in (post,announcement,text("dev/readme82.txt")))
    assert "Feedback" in text("dev/readme82.txt")
    links=re.findall(r'\[url=([^\]]+)\]',post,flags=re.I)
    assert post.startswith(f'[size=3][b]CarrierPrism {version} ')
    assert sorted(re.findall(r'\{\{(\w+)\}\}',post))==['EXE_HASH','MB','ZIP_HASH']
    assert len(links)==len(set(links))==9 and post.count('[spoiler=')==post.count('[/spoiler]')==6
    assert all(url.startswith(project+'/') or url=='https://github.com/carrierselector/CarrierSelector/releases/tag/v7.1.1' for url in links)
    previous={item['version'] for item in json.loads(text('app/Assets/PublishedArchives.json'))}
    listed=re.findall(r'^\[b\](\d+\.\d+\.\d+)\[/b\]',post,re.M)
    # A correct URL can still sit beside a stale visible version label.
    buttons=re.findall(r'^\[b\]Версия: ([^\[]+)\[/b\] +\[url=([^\]]+)\]',post,re.M)
    assert buttons==[(version,project+prefix+'Portable-Windows-x64.zip')],buttons
    assert listed==sorted(previous|{version},key=lambda v:tuple(map(int,v.split('.'))),reverse=True)
    assert '«Проверить файлы»' in post or 'Восстановление → Проверить файлы' in post
    assert 'Возврат' in post or 'возврат' in post
    assert post.index('iPad Wi-Fi + Cellular')<post.index('[spoiler=История версий]')
    assert 'yvl86' in post and 'авторам CarrierSelector' not in post
    assert not re.search(r'(?<!\()\b\d{2}[A-Z]\d{2,5}[a-z]?\b',post)
    actual=[url for url in links if '/releases/download/' in url]
    if any(not url.startswith(project+'/')for url in actual):
        raise ValueError('Unexpected public download location')
    expected={url.removeprefix(project) for url in actual}
    previews={n.value for n in ast.walk(ast.parse(text(preview))) if isinstance(n,ast.Constant)
              and isinstance(n.value,str) and n.value.startswith('/releases/download/')}
    if not required<=expected<=allowed or previews!=expected:
        raise ValueError('The announcement and preview must refer to the current release assets')

def check_identity(root, version, name):
    def item(tag):
        matches=root.findall('.//{*}'+tag)
        if len(matches)!=1:
            raise ValueError(f'Expected exactly one {tag} in the launch manifest')
        return matches[0]
    meta=item('assemblyIdentity')
    expected={'name':name,'version':version+'.0','processorArchitecture':'amd64','type':'win32'}
    if any(meta.get(k)!=v for k,v in expected.items()):
        raise ValueError(f'Incorrect launch manifest for {name} {version}')
    if item('requestedExecutionLevel').attrib!={'level':'asInvoker','uiAccess':'false'}:
        raise ValueError('Do not request elevation')
    if item('longPathAware').text!='true' or item('dpiAwareness').text.split(',')[0]!='PerMonitorV2':
        raise ValueError('Long paths or per-monitor DPI support lost')
    if item('supportedOS').get('Id')!='{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}':
        raise ValueError('Windows application compatibility mismatch')


def check_exe(file, version, name):
    """Read only PE data. This never starts a candidate application."""
    import pefile
    expected=tuple(map(int,(version+'.0').split('.')))
    with pefile.PE(str(file),fast_load=True) as pe:
        pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_RESOURCE']])
        if pe.FILE_HEADER.Machine!=0x8664 or pe.OPTIONAL_HEADER.Subsystem!=2:
            raise ValueError('Expected Windows GUI x64')
        identities=[]
        for node in pe.DIRECTORY_ENTRY_RESOURCE.entries:
            if node.id==24:
                for resource in node.directory.entries:
                    if resource.id!=1:
                        raise ValueError('Unexpected manifest ID')
                    for locale in resource.directory.entries:
                        r=locale.data.struct
                        identities.append(ET.fromstring(pe.get_data(r.OffsetToData,r.Size)))
        if not identities or len(pe.VS_FIXEDFILEINFO)!=1:
            raise ValueError('Missing manifest or file version')
        for root in identities:
            check_identity(root,version,name)
        for label in ('FileVersion','ProductVersion'):
            info=pe.VS_FIXEDFILEINFO[0]
            hi,lo=(getattr(info,label+suffix) for suffix in ('MS','LS'))
            if (hi>>16,hi&65535,lo>>16,lo&65535)!=expected:
                raise ValueError(f'Inconsistent {label} for {name}')
    print('PASS',name,version,'x64 manifest, desktop, DPI, long paths, product and file version')


def inspect_binary():
    import argparse
    parser=argparse.ArgumentParser()
    parser.add_argument('--exe',type=Path)
    parser.add_argument('--startup',type=Path)
    args=parser.parse_args()
    version=ET.parse(ROOT/'app/CarrierSelector.csproj').findtext('./PropertyGroup/Version')
    for exe,label in [(args.exe,'CarrierPrism.Windows'),(args.startup,'CarrierPrism.StartCheck')]:
        if exe:
            check_exe(exe,version,label)


def check_components(project):
    """Keep offline documentation in step with the project's pinned inputs."""
    lang=project.findtext('./PropertyGroup/LangVersion')
    fx=project.findtext('./PropertyGroup/RuntimeFrameworkVersion')
    sdk=project.findtext('./PropertyGroup/TargetFramework')
    assert fx and sdk.startswith('net'+'.'.join(fx.split('.')[:2])+'-')
    versions=dict(re.findall(r'^([\w.-]+)==(\S+) ',text('dev/requirements-315.lock'),re.M))
    docs=text('dev/readme82.txt')
    for lib in ('pymobiledevice3','cryptography','ecdsa'):
        assert lib+' '+versions[lib] in docs,lib
    cpython=re.search(r"python[.](\d+\.\d+\.\d+)[.]nupkg",text('dev/build82.ps1')).group(1)
    for spec in ('.NET '+fx,'C# '+lang.split('.')[0],'CPython '+cpython):
        assert spec in docs, spec

def check_quick_start(version):
    """Stop the build if packaged help describes data or controls that are absent."""
    import json
    import zipfile
    doc=text('dev/readme82.txt')
    history=json.loads(text('app/Assets/PublishedArchives.json'))
    versions=sorted({h['version'] for h in history}, key=lambda v:tuple(map(int,v.split('.'))))
    assert f"ЧТО НОВОГО В {version}" in doc
    count=len(history)
    form='архивов' if 11<=count%100<=14 else (
        'архив' if count%10==1 else 'архива' if count%10 in (2,3,4) else 'архивов')
    assert re.search(rf'(?<!\d){count} {form}\b',doc) and f"от {versions[0]} до {versions[-1]}" in doc
    with zipfile.ZipFile(ROOT/'engine/AppleCatalogs.zip') as archive:
        catalogs=len(json.loads(archive.read('sources.json')))
    assert f"{catalogs} каталог" in doc
    examples=json.loads(text('app/Assets/GuideExamples.json'))['snapshots']
    examples.extend(json.loads(f.read_bytes()) for f in (ROOT/'app/Assets/Guides').glob('*.json'))
    assert f"{len(examples)} примеров" in doc
    for view, labels in {
        'Recovery':['Проверить файлы','Вернуть исходный профиль','Сбросить привязку'],
        'Snapshot':['Что изменилось на моих SIM','История SIM','Сохранить снимок'],
        'LibraryPackage':['Три профиля рядом'],
        'LibraryArchive':['Сравнить выпуски'],
        'SetupConditions':['Регион и перенос номера'],
        'SetupWishes':['Что ещё важно'],
        'CallCheck':['Звонки и SMS'],
        'Support':['Скопировать сводку'],
        'Tools':['Проверить ZIP','Совместимость'],
        'ProjectDownload':['Распознать ZIP программы','Сверить ZIP программы','Как обновить'],
    }.items():
        source=text(f'app/Views/{view}.cs')
        for label in labels:
            assert label in source and label in doc, (view,label)
    assert '8.9.0' in doc and 'Новые точки' in doc and '8.10.0' in doc
    compact=" ".join(doc.split())
    assert "После записи на устройство не подменяйте текущую Data" in compact
    assert "Повторно устанавливать профиль из-за обновления программы не требуется" in compact
    assert not re.search(r'(?:(?<![A-Za-z])[A-Za-z]:[\\/]|@(?:VERSION|DATE)@|(?:^|\s)4\u041f\u0414\u0410\b)',doc,re.I)


def check():
    if not __debug__:raise RuntimeError('Assertions required')
    project=ET.parse(ROOT/'app/CarrierSelector.csproj')
    check_components(project)
    # A Git checkout and a source ZIP must embed the same version and names.
    for field, value in (('Deterministic','true'),
                         ('IncludeSourceRevisionInInformationalVersion','false'),
                         ('PathMap','$(MSBuildProjectDirectory)=/_/app')):
        assert project.findtext('./PropertyGroup/'+field)==value,field
    version=project.findtext('./PropertyGroup/Version')
    assert re.fullmatch(r'[1-9]\d{0,2}(?:\.(?:0|[1-9]\d{0,2})){2}',version)
    for field in ('AssemblyVersion','FileVersion'):
        assert project.findtext('./PropertyGroup/'+field)==version+'.0',field
    name=f'CarrierPrism-{version}-Portable-Windows-x64.zip'
    for path,key,value in (
            ('engine/lib/carrier_app.py','APP_VERSION',version),
            ('engine/lib/carrier_cdn/http.py','USER_AGENT',f'CarrierPrism/{version}'),
            ('dev/portable82.py','NAME',name),('dev/preview82.py','zipname',name)):
        check_assignment(text(path),key,value,path)
    check_downloads(version)
    check_quick_start(version)
    check_identity(ET.parse(ROOT/'app/app.manifest').getroot(),version,'CarrierPrism.Windows')
    check_identity(ET.parse(ROOT/'startup/start.manifest').getroot(),version,'CarrierPrism.StartCheck')
    prefixes={
        'dev/build82.ps1':'artifacts/package/'+name,
        'dev/table82.py':f'CarrierPrism <b>{version}</b>',
        'dev/readme82.txt':f'CarrierPrism {version} ',
        'dev/post82.txt':f'CarrierPrism {version} ',
        'qa/portable.py':f"data['release']=='{version}'",
        'qa/upgrade.py':f' -> {version}, settings, favorites',
        'BUILD.md':name
    }
    for path,marker in prefixes.items():
        assert marker in text(path),f'{path}: expected {marker}'
    assert f"app.command('health')['release']=='{version}'" in text('qa/upgrade.py')
    assert text('dev/readme82.txt').startswith(prefixes['dev/readme82.txt'])
    for path in ('dev/details82.txt','dev/preview82.py'):
        data=text(path)
        assert f'/releases/download/v{version}/{name}' in data,path
        refs=re.findall(r'/(?:download|blob|tree|releases/tag)/v(\d+\.\d+\.\d+)',data)
        assert set(refs)=={version,'7.1.1'},(path,refs)
    for path in ('dev/readme82.txt','dev/details82.txt'):
        data=text(path)
        assert '4\u041f\u0414\u0410' not in data and '4PDA' in data and 'yvl86' in data,path
    print('PASS',version,name,'versions, binary, links and documentation')

if __name__=='__main__':
    check()
    inspect_binary()
