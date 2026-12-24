"""Fail a package build when a public version or a download URL has drifted."""
from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[1]
def text(rel):return (ROOT/rel).read_text('utf-8-sig')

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
    check_identity(ET.parse(ROOT/'app/app.manifest').getroot(),version,'CarrierPrism.Windows')
    check_identity(ET.parse(ROOT/'startup/start.manifest').getroot(),version,'CarrierPrism.StartCheck')
    prefixes={
        'engine/lib/carrier_app.py':f'APP_VERSION = "{version}"',
        'engine/lib/carrier_cdn/http.py':f'USER_AGENT = "CarrierPrism/{version}"',
        'dev/portable82.py':f"NAME='{name}'",
        'dev/build82.ps1':'artifacts/package/'+name,
        'dev/preview82.py':f"zipname='{name}'",
        'dev/table82.py':f'CarrierPrism <b>{version}</b>',
        'dev/readme82.txt':f'CarrierPrism {version} ',
        'dev/post82.txt':f'CarrierPrism {version} ',
        'qa/portable.py':f"data['release']=='{version}'",
        'qa/upgrade.py':f' -> {version}, settings, favorites',
        'BUILD.md':name
    }
    for path,marker in prefixes.items():
        assert marker in text(path),f'{path}: expected {marker}'
    assert text('dev/readme82.txt').startswith(prefixes['dev/readme82.txt'])
    for path in ('dev/post82.txt','dev/preview82.py'):
        data=text(path)
        assert f'/releases/download/v{version}/{name}' in data,path
        refs=re.findall(r'/(?:download|blob|tree|releases/tag)/v(\d+\.\d+\.\d+)',data)
        assert set(refs)=={version,'7.1.1'},(path,refs)
    for path in ('dev/readme82.txt','dev/post82.txt'):
        data=text(path)
        assert '4\u041f\u0414\u0410' not in data and '4PDA' in data and 'yvl86' in data,path
    print('PASS',version,name,'versions, binary, links and documentation')

if __name__=='__main__':
    check()
    inspect_binary()
