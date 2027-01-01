"""Reproduce the read-only, embedded notes from CarrierPrism Windows v8.14.1.
Use a *new* staging directory. The regular Cross build uses the finished asset
and doesn't need any Windows libraries or the Windows project.
"""
from pathlib import Path
import hashlib
import shutil
import sys
import xml.etree.ElementTree as ET

MANIFEST = '7df73067c2d1fa94b90ae046a7c34bd50131fabefdd56b1b6ccfd0597eeeecb4'
TABLES = {
    'PublicLabels.json':'78492f00d14813f86a424a4b84198be4a75489713791834215b5e454fcad835f',
    'CarrierNames.json':'4ff642cc2842eaed1f284c0e7548e59d3695281f1a26d0f32a4b21215c57cdfe',
    'MessageCenters.json':'459a719571a717ffaa23ee9da60bdb78a77530fe453f18e9cde389e8067e1cca',
}
def verify(file, wanted):
    if file.is_symlink() or hashlib.sha256(file.read_bytes()).hexdigest() != wanted:
        raise ValueError(f'Unexpected file {file.name}')
def prepare(root, portable, stage):
    root, portable, stage = (Path(z).resolve() for z in (root,portable,stage))
    manifest = root/'Source.sha256'
    verify(manifest, MANIFEST)
    if stage.exists() or stage.is_relative_to(root) or stage.is_relative_to(portable):
        raise ValueError('A separate new working directory is required')
    stage.mkdir(parents=True)
    for line in manifest.read_text(encoding='utf-8-sig').splitlines():
        digest, name = line.split('  ',1)
        if name.startswith('app/') or name in ('global.json','NuGet.Config'):
            src = (root/name).resolve(strict=True)
            if not src.is_relative_to(root) or not (stage/name).resolve().is_relative_to(stage):
                raise ValueError(name)
            verify(src,digest)
            (stage/name).parent.mkdir(parents=True,exist_ok=True)
            shutil.copyfile(src,stage/name)
    public = stage/'artifacts'/'portable'
    public.mkdir(parents=True)
    for name,digest in TABLES.items():
        verify(portable/name,digest)
        shutil.copyfile(portable/name,public/name)
    project = stage/'app'/'CarrierSelector.csproj'
    xml = ET.parse(project)
    props = xml.find('PropertyGroup')
    props.find('OutputType').text = 'Exe'
    ET.SubElement(props,'DisableWinExeOutputInference').text='true'
    ET.SubElement(props,'StartupObject').text='CarrierSelector.CrossEvidence'
    # Never embed or copy a transport, a device engine or an installable profile.
    for group in xml.findall('ItemGroup'):
        for item in list(group):
            name = item.get('Include','')
            if name.startswith('../') and not (item.tag=='EmbeddedResource' and Path(name).name in TABLES):
                group.remove(item)
    xml.write(project,encoding='utf-8')
    shutil.copyfile(Path(__file__).with_name('Export.cs'), stage/'app'/'Export.cs')
    return project
if __name__=='__main__':
    print(prepare(*sys.argv[1:]))
