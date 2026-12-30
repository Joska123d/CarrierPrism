# CPython 3.15 x64. Generate the data and module inventory, no executable bootloader.
import sys, os, json
from pathlib import Path
from PyInstaller.utils.hooks import collect_data_files,copy_metadata
root=Path(SPECPATH).parent.resolve()
aux=[]
for name in ('pymobiledevice3','cryptography','pyhpke','lzfse','libfsapfs-python','ecdsa','six'):
    aux+=copy_metadata(name)
# Keep service data files, exclude the standalone IPython CLI and unused editors.
aux+=collect_data_files('pymobiledevice3',excludes=['**/*.py','**/*.pyi','**/__pycache__/**'])
hidden=['carrier_cdn.snapshot','carrier_cdn.snapshot_id','carrier_cdn.reference','carrier_cdn.origin','carrier_cdn.signing_formats','carrier_cdn.signing_review','carrier_cdn.originals','carrier_cdn.probe','carrier_cdn.pinned_transport','ecdsa','ecdsa.util','six','pyfsapfs','lzfse','carrier_cdn.integration','carrier_cdn.ota','carrier_cdn.ota_archive',
        'carrier_cdn.apple_feed','carrier_cdn.tablets','pymobiledevice3.lockdown','pymobiledevice3.usbmux',
        'pymobiledevice3.services.installation_proxy','pymobiledevice3.services.os_trace',
        'pymobiledevice3.services.diagnostics','pymobiledevice3.exceptions','pyhpke',
        'tools.read_phone_carrier_state','tools.install_prepared_pair','carrier_app','cs_service',
        'cs_packages','cs_snapshot','cs_interests','cs_verification','cs_releases','cs_status','cs_operations','device_reconnect','gui_backend','gui_polish','device_art',
        'cryptography.hazmat.primitives.asymmetric.ec','cryptography.hazmat.primitives.asymmetric.utils']
sys.setrecursionlimit(5500)
a=Analysis([str(root/'engine/adapter_start.py')],pathex=[str(root/'engine'),str(root/'engine/lib')],
           binaries=[],datas=aux,hiddenimports=hidden,
           hookspath=[],hooksconfig={},runtime_hooks=[],
           excludes=['PIL','tkinter','_tkinter','IPython','jedi','pytest','notebook','idlelib','test','turtledemo',
                     'pymobiledevice3.cli','pymobiledevice3.__main__','pymobiledevice3.tunneld','av'],
           noarchive=False,optimize=0)
from PyInstaller.config import CONF
where=Path(CONF['workpath'])
(where/'analysis.json').write_text(json.dumps({k:getattr(a,k)for k in ('pure','binaries','datas','scripts')},ensure_ascii=False,indent=1),'utf-8')
print('Inventory',len(a.pure),len(a.binaries),len(a.datas))
