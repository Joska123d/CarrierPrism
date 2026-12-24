"""Only for the isolated WPF test. No production USB endpoint is opened."""
import os
from pathlib import Path
import sys
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]
folder=Path(os.environ['LOCALAPPDATA']).resolve()
mode=os.environ.get('TEST_MODE')
if (not __debug__ or mode not in ('usbbench','usbguard','usbupdate','usbpad','usbpadx','usbpad5')
        or os.environ.get('USBMUXD_SOCKET_ADDRESS')!='127.0.0.1:0'
        or folder.name!='home' or folder.parent.parent!=(ROOT/'tmp').resolve()):
    raise SystemExit('Isolated USB simulator required')
sys.path.insert(0,str(folder.parent/'simulator'))
from reconnect_virtual import attached_runtime,core
from legacy_fixtures.fake_phone import FakePhone,Sim
from cs_service import run

def main():
    wire=sys.stdout
    sys.stdout=sys.stderr
    home=folder/'Data'
    assert home.resolve()==home and (home/'cdn/indexes').is_dir()
    assert Path(core.__file__).resolve().is_relative_to(ROOT/'engine/lib')
    update=mode=='usbupdate'
    native="74.0" if update else "73.0"
    sims=[Sim("kOne","250200000000001","8970200000000000011","250","20","com.apple.Tele2_ru",native),
          Sim("kTwo","250020000000002","8970020000000000022","250","02","com.apple.MegaFon_ru",native)]
    phone=FakePhone(sims,product="iPhone18,1",hardware="V53AP",ios="27.3" if update else "27.2.1",
                    build="24C69" if update else "24B156")
    if mode.startswith('usbpad'):
        from tablet_catalogs import TABLETS
        product={'usbpad':'iPad13,6','usbpadx':'iPad13,7','usbpad5':'iPad17,2'}[mode]
        sims=[Sim('kOne','250020000000002','8970020000000000022','250','02','com.apple.MegaFon_ru','74.0')]
        phone=FakePhone(sims,product=product,hardware=TABLETS[product][0],ios='27.3',build='24C69')
    if update:
        for line in sims:
            line.bundle='com.apple.MobiCom_mn'
            line.version='73.0'
            line.user_active=True
    names={line.selector:str(i) for i,line in enumerate(sims,1)}
    phone.absent_after_restart=2
    with attached_runtime(home,ROOT/'artifacts/portable/profiles.zip',phone), \
            patch.object(sys,'argv',['virtual','device']),patch.object(sys,'stdout',wire):
        if mode=='usbguard':
            send=core._dispatch
            async def interrupt(*a,**kw):
                result=await send(*a,**kw)
                root=core.state_root()
                assert root.resolve().is_relative_to(home)
                candidates=[record for record in (root/'baselines').glob('*.json')
                            if core.read_private_receipt(record)['original']['bundle_identifier']=='com.apple.MegaFon_ru']
                assert len(candidates)==1
                candidates[0].rename(home/'second-offline.json')
                return result
            with patch.object(core,"_dispatch",interrupt):
                run()
        else:
            run()
    # Numeric counters are sufficient to check that dismissal caused no transfer.
    suffix=''.join(' '+names[s] for s in phone.sent_selectors) if update else ''
    (folder.parent/'transfers.txt').write_text(f'{phone.restarts} {len(phone.sent_selectors)}{suffix}\n','ascii')


if __name__=='__main__':
    main()
