"""Offline transport exercise with verified iPadOS catalogs, never physical USB."""
import argparse
import json
import re
from pathlib import Path
import shutil
import sys
import tempfile

from reconnect_virtual import ROOT, Request, attached_runtime, core, op, privacy_check
from tablet_catalogs import TABLETS


CONFIRM_CHANGES=('otherBoard','otherSim','lostReceipt','changedReceipt','lostRollback',
                 'lostIndex','lostSource','lostBoth','editedManifest','damagedSource')


def simulate_interruption(home, phone, mode):
    root=core.state_root()
    assert root.resolve().is_relative_to(home.resolve())
    receipt,=(root/'baselines').glob('*.json')
    source=json.loads(receipt.read_text(encoding='utf-8-sig'))
    assert source['original']['bundle_identifier']=='com.apple.MegaFon_ru'
    if mode=='otherBoard':
        phone.hardware='J518xAP'
    if mode=='otherSim':
        phone.sims[0].iccid='8970020000000000038'
    if mode=='lostReceipt':
        receipt.rename(receipt.with_suffix('.offline'))
    if mode=='changedReceipt':
        source['original']['bundle_version']='74.1'
        core.write_receipt(receipt,source)
    if mode in ('lostRollback','lostBoth'):
        prepared=(root/source['rollback']['package']).resolve()
        assert prepared.is_relative_to(home.resolve())
        archive,=prepared.glob('*.ipcc')
        archive.rename(archive.with_suffix('.unavailable.ipcc'))
    if mode=='editedManifest':
        path=root/source['rollback']['package']/'manifest.json'
        assert path.resolve().is_relative_to(home.resolve())
        manifest=json.loads(path.read_text(encoding="utf-8-sig"))
        manifest['prepared_from']['build']="24C67"
        core.write_receipt(path,manifest)
    if mode=='lostIndex':
        index,=(home/'cdn/indexes').glob('*.json')
        index.rename(index.with_suffix('.offline'))
    if mode=='damagedSource':
        bundle,=(home/'cdn').rglob('MegaFon_ru.bundle')
        (bundle/'carrier.plist').write_bytes(b"unfinished")
    if mode in ('lostSource','lostBoth'):
        bundle,=(home/'cdn').rglob('MegaFon_ru.bundle')
        (bundle/'carrier.plist').rename(bundle/'carrier.offline')


def run(home, phone, catalog, profiles, mode):
    shutil.copytree(catalog,home/'cdn')
    capture=[]
    prompts=[]
    probe=[phone.udid,home.name]+[v for sim in phone.sims for v in (sim.imsi,sim.iccid)]
    with attached_runtime(home,profiles,phone):
        ws=op.Workspace()
        def call(action,**args):
            def event(row):
                capture.append(json.dumps(row,ensure_ascii=False))
                if row['type']=='confirm':
                    prompts.append(row['kindName'])
                    if mode in CONFIRM_CHANGES:
                        assert prompts==['INSTALL']
                        simulate_interruption(home,phone,mode)
                    query.reply(row['nonce'],mode=='return' or mode in CONFIRM_CHANGES)
            query=Request(1,action,ws,event)
            result=query.execute(args)
            capture.append(json.dumps(result,ensure_ascii=False))
            return result
        read=call('read')
        assert read['success'],(read.get('code'),read.get('message'))
        view=read['data']
        assert view['ready'],view.get('warning')
        lines=view['lines']
        rows={r['name']:r for r in view['rows']}
        use=[slot for slot,line in lines.items() if line['usable']]
        print(mode,phone.product,view['target'],len(view['rows']),list(rows),use,[(l['profile'],l['status']) for l in lines.values()],flush=True)
        assert all(r['source']=='apple' and r['eligible'] for r in rows.values())
        assert not any(row.get('recommended') for row in rows.values())
        if mode in ('m1x','m5','missing','two','none'):
            assert not use and not view['handle'] and not ws.verified and not ws.selection
            if mode=='two':
                assert len(lines)==2 and all('одна активная SIM' in one['status'] for one in lines.values())
            elif mode=='none':
                assert not lines
            else:
                assert 'точного исходного' in lines['kOne']['status']
                if mode=='m1x':assert not rows
                if mode=='m5':assert 'MobiCom_mn' in rows and 'MegaFon_ru' not in rows
                if mode=='missing':assert rows['MegaFon_ru']['version']=='74.0'
                assert 'iPad' in view['warning'] and 'Загрузк' in view['warning'], view.get('warning')
                assert ('совместим' if mode=='m1x' else 'возврата') in view['warning'],view['warning']
                assert view['restriction']==('tablet-compatibility' if mode=='m1x' else 'tablet-return')
                print('reason',mode,view['warning'],flush=True)
            for verb in ('bind','restore','reset','rollback','updates','apply'):
                attempt=call(verb,handle='old',choices={'kOne':'MobiCom_mn'},slots=['kOne'])
                assert not attempt['success'] and not prompts
        else:
            assert not view['restriction']
            assert len(use)==1 and view['handle'] and 'MobiCom_mn' in rows
            for verb in ('reset','rollback','updates','apply'):
                attempt=call(verb,handle=view['handle'],slots=use)
                assert not attempt['success'] and not prompts and 'iPad' in attempt['message'],attempt
        if mode=='return':
            assert use==['kOne']
            assert view['handle'] and rows['MobiCom_mn']['eligible']
            result=call('bind',handle=view['handle'],choices={'kOne':rows['MobiCom_mn']['key']})
            print('initial',result.get('success'),result.get('message') or result['data']['status'],prompts,flush=True)
            assert result['success'] and result['data']['status']=='reported'
            after=call('read')['data']
            assert after['observation']['matched']
            assert after['lines']['kOne']['profile']=='MobiCom_mn'
            result=call('restore',handle=after['handle'],slots=['kOne'])
            print('return',result.get('success'),result.get('message') or result['data']['status'],prompts,flush=True)
            assert result['success'] and result['data']['status']=='reported'
            final=call('read')['data']
            assert final['observation']['matched']
            assert final['lines']['kOne']['profile']=='MegaFon_ru'
            assert len(phone.sent_selectors)==phone.restarts==2 and phone.resets==0
            assert phone.sent_selectors==[phone.sims[0].selector]*2
            assert not phone.orphans and prompts==['INSTALL','RESTORE']
        elif mode in CONFIRM_CHANGES:
            result=call('bind',handle=view['handle'],choices={'kOne':rows['MobiCom_mn']['key']})
            print('interruption',mode,result.get('code'),result.get('message'),len(phone.sent_selectors),phone.restarts,prompts,flush=True)
            assert not result['success'] and result['code']=='not-sent' and prompts==['INSTALL']
            assert not phone.sent_selectors and not phone.restarts
            assert not list(core.state_root().glob('*.once'))
            if mode=='lostReceipt':assert not list((core.state_root()/'baselines').glob('*.json'))
            if mode=='lostIndex':assert 'Обновите список пакетов' in result['message'],result
            elif mode not in ('otherBoard','otherSim'):assert 'пакет для возврата' in result['message'],result
        elif mode=='decline':
            result=call('bind',handle=view['handle'],choices={'kOne':rows['MobiCom_mn']['key']})
            assert result['success'] and result['data']['status']=='cancelled'
            assert not phone.sent_selectors and not phone.restarts and prompts==['INSTALL']
            assert not ws.handle and not ws.selection
        else:
            assert not phone.sent_selectors and not phone.restarts
    privacy_check(home,probe,capture,mode)
    screens=[]
    for frame in capture:
        part=json.loads(frame)
        for field in ("text","label","prompt","summary","details","message"):
            text=part.get(field)
            if isinstance(text,str):
                screens.append(text)
    visible="\n".join(screens)
    compare=visible.replace("Голосовые услуги iPhone на планшет не переносятся.","")
    assert not re.search(r"\b(?:телефон\w*|iPhone|пункт\w*\s+[347]|INSTALL|RESTORE|Complete)\b",compare,re.I), mode
    if "INSTALL" in prompts:
        assert "Голосовые услуги iPhone на планшет не переносятся." in visible
    if mode=='return':
        assert "пакет передан" in visible and "Устройство перезагружается" in visible
    print("PRESENTATION",mode,len(screens),flush=True)


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--original',type=Path,required=True)
    parser.add_argument('--catalog-root',type=Path,default=ROOT/'tmp')
    parser.add_argument('--profiles',type=Path,default=ROOT/'artifacts/portable/profiles.zip')
    parser.add_argument('--modes',nargs='+',default=['m1','m1x','m5','missing','two','none','decline','return',*CONFIRM_CHANGES])
    args=parser.parse_args()
    assert __debug__ and Path(core.__file__).resolve().is_relative_to(ROOT/'engine/lib')
    sys.path.append(str(args.original.resolve()))
    from legacy_fixtures.fake_phone import FakePhone,Sim
    for mode in args.modes:
        product={'m1x':'iPad13,7','m5':'iPad17,2'}.get(mode,'iPad13,6')
        board,tag=TABLETS[product]
        data=args.catalog_root/('tablet-catalog-'+tag+'-signed')/'Data/cdn'
        sims=[Sim('kOne','250020000000002','8970020000000000022','250','02','com.apple.MegaFon_ru',
                  '74.1' if mode=='missing' else '74.0')]
        if mode=='none':sims=[]
        if mode=='two':
            sims.append(Sim('kTwo','250010000000003','8970010000000000033','250','01','com.apple.MTS_ru','74.0'))
        phone=FakePhone(sims,product=product,hardware=board,ios='27.3',build='24C69')
        with tempfile.TemporaryDirectory(prefix='Prism-iPad-') as tmp:
            run(Path(tmp),phone,data,args.profiles,mode)
        print('PASS',mode,flush=True)


if __name__=='__main__':main()
