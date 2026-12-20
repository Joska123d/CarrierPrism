"""Fail a package build when a public version or a download URL has drifted."""
from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[1]
def text(rel):return (ROOT/rel).read_text('utf-8-sig')

def check():
    if not __debug__:raise RuntimeError('Assertions required')
    project=ET.parse(ROOT/'app/CarrierSelector.csproj')
    version=project.findtext('./PropertyGroup/Version')
    assert re.fullmatch(r'[1-9]\d{0,2}(?:\.(?:0|[1-9]\d{0,2})){2}',version)
    for field in ('AssemblyVersion','FileVersion'):
        assert project.findtext('./PropertyGroup/'+field)==version+'.0',field
    name=f'CarrierPrism-{version}-Portable-Windows-x64.zip'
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

if __name__=='__main__':check()
