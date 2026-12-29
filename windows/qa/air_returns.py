"""iPhone Air, iOS 27.4 beta 1. Only a temporary home and simulated USB.

Use a separate test cache containing the signed CTM_mo and VimpelCom_ru
packages from 24D5036l. --full-window uses the production observation timeout.
"""
from pathlib import Path
import argparse
import json
import shutil
import sys
import tempfile
import time
from unittest.mock import patch

from reconnect_virtual import ROOT, Request, attached_runtime, core, op, privacy_check


def exercise(cache,profiles,slot,mode,seconds):
    from legacy_fixtures.fake_phone import FakePhone, Sim
    real_window = seconds == core.VERIFY_TIMEOUT
    poll = core.POLL_INTERVAL if real_window else .035
    production_wait = core.wait_for_reset
    async def monitored_wait(*args, **kwargs):
        # The phone's synthetic disconnect remains accelerated, but the
        # production wait after USB reconnect retains its own real cadence.
        with patch.object(core,'POLL_INTERVAL',poll):
            return await production_wait(*args,**kwargs)
    system=('com.apple.VimpelCom_ru','74.5')
    applied=('com.apple.CTM_mo','74.5.1')
    sibling='kTwo' if slot=='kOne' else 'kOne'
    owner=Sim(slot,'250990000000001','8970990000000000011','250','99',*system)
    other=Sim(sibling,'250020000000002','8970020000000000022','250','02','com.apple.MegaFon_ru','74.5')
    phone=FakePhone(sorted([owner,other],key=lambda s:s.slot),product='iPhone18,4',hardware='D23AP',
                    ios='27.4',build='24D5036l')
    with tempfile.TemporaryDirectory(prefix='Air-qa-') as name:
        home=Path(name).resolve()
        captures=[]
        phases=[]
        ticks=[]
        prompts=[]
        def record(data):
            captures.append(json.dumps(data,ensure_ascii=False))
        shutil.copytree(cache,home/'cdn')
        with attached_runtime(home,profiles,phone):
            ws=op.Workspace()
            def call(method,**fields):
                def out(event):
                    record(event)
                    if event['type']=='confirm':
                        assert set(event['targets'])=={slot}
                        approved={'INSTALL':applied,'RESET':system}
                        tag=event['kindName']
                        expected=approved[tag]
                        assert event['targets'][slot]==[expected[0].removeprefix('com.apple.'),expected[1]]
                        prompts.append(tag)
                        req.reply(event['nonce'],True)
                    if event['type']=='reconnect':
                        phases.append(event['phase'])
                        if event['phase'] in ('boot','version','lines'):
                            ticks.append(event['remaining'])
                req=Request(1,method,ws,out)
                response=req.execute(fields)
                record(response)
                assert response['success'],(method,response.get('code'))
                return response['data']

            if mode=='catalog-loss':
                # Exercise a run with a completely missing local index, a
                # recovery, then a different failure after a valid reading.
                local=home/'cdn'/'indexes'
                hidden=home/'cdn'/'qa-saved'
                assert local.is_dir() and not hidden.exists()
                local.rename(hidden)
                try:
                    empty=call('read')
                finally:
                    hidden.rename(local)
                restored=call('read')
                assert restored['ready'] and restored['handle']
                with patch.object(ws.engine,'profile_inventory',side_effect=OSError('synthetic unavailable index')):
                    interrupted=call('read')
                assert not ws.handle and not ws.verified and not ws.eligible_slots and not ws.selection
                assert not phone.sent_selectors and not prompts
                retry=call('read')
                assert retry['ready'] and retry['handle'] and retry['handle']!=restored['handle']
                for name,row in (('empty',empty),('fault',interrupted),('retry',retry)):
                    brief=[(k,v.get('identified'),v.get('usable'))for k,v in sorted(row['lines'].items())]
                    print('OBSERVATION',name,row['ready'],len(row['rows']),brief,flush=True)
                for frame in (empty,interrupted):
                    assert not frame['ready'] and not frame['handle'] and not frame['context'] and frame['warning']
                    assert len(frame['lines'])==2 and all(r['identified'] for r in frame['lines'].values())
                    assert frame['lines'][slot]['profile']=='VimpelCom_ru'
                assert not retry['warning'] and not phone.sent_selectors
                privacy_check(home,[phone.udid,home.name,owner.imsi,owner.iccid,other.imsi,other.iccid],captures,slot+' '+mode)
                return

            original=call('read')
            assert original['ready']and original['handle']
            choice,=[p for p in original['rows']if p['name']=='CTM_mo' and p['state']=='saved']
            assert choice['original'] and choice['eligible']
            result=call('bind',handle=ws.handle,choices={slot:choice['key']})
            assert result['status']=='reported'
            after=call('read')
            assert after['observation']['matched'] and (owner.bundle,owner.version)==applied
            before=next(r for r in ws.engine.snapshot['lines']if r['slot']==slot)
            baseline=core.load_baseline(before)
            assert baseline and (baseline.get('bundle_identifier'),baseline.get('bundle_version'))==system
            assert core.load_binding(before)['status']==core.BINDING_BOUND
            phases.clear()
            ticks.clear()
            turns=0
            samples=[]
            untouched=phone.rows
            def rows():
                nonlocal turns
                if phone.resets and phone.restarts>=2:
                    turns+=1
                    samples.append(time.monotonic())
                    if mode=='late' and turns==4:
                        owner.bundle,owner.version=system
                return untouched()
            if mode!='native':
                phone.reverts[owner.selector]=applied if mode!='same-number' else (applied[0],system[1])
            if mode=='generic':
                phone.reverts[owner.selector]=('com.apple.Unknown',applied[1])
            start=time.monotonic()
            cpu=time.process_time()
            with patch.object(phone,'rows',rows),patch.object(core,'VERIFY_TIMEOUT',seconds), \
                    patch.object(core,'wait_for_reset',monitored_wait):
                response=call('reset',handle=ws.handle,slots=[slot])
            elapsed=time.monotonic()-start
            cpu=time.process_time()-cpu
            intervals=[round(b-a,3) for a,b in zip(samples,samples[1:])]
            matched=mode in ('native','late')
            assert response['status']==('reported' if matched else 'unconfirmed'),response.get('status')
            assert response.get('profileMismatch',False) is (not matched and mode!='generic')
            assert not ws.handle and phone.sent_selectors==[owner.selector]*2
            assert phone.resets==1 and phone.restarts==2 and prompts==['INSTALL','RESET']
            assert core.load_binding(before)['status']==(core.BINDING_UNBOUND if matched else core.BINDING_PENDING)
            assert phases[0]=='down' and phases[-1]=='end'
            if mode=='generic':
                assert 'version' not in phases and 'lines' in phases and not ws.observation
                assert ('SIM 1' if slot=='kOne' else 'SIM 2') in response['message']
                assert 'недостаточно данных' in response['message'] and 'Дождитесь включения' not in response['message']
            elif not matched:
                assert elapsed>=seconds-.08 and 'не повторяйте' in response['message'].lower()
                target='SIM 1' if slot=='kOne' else 'SIM 2'
                detail='название отличается' if mode=='same-number' else 'прежний профиль (74.5.1)'
                assert target in response['message'] and detail in response['message'],response['message']
                assert '74.5' in response['message'] and 'Дождитесь включения' not in response['message']
                assert 'version' in phases
                assert not ws.observation
                assert ticks and ticks==sorted(ticks,reverse=True) and ticks[0]>=seconds-.5
                if real_window:
                    assert 0<elapsed-seconds<12 and seconds/poll-5<=turns<=seconds/poll
                    assert min(intervals)>=poll-.06 and len(set(ticks))>=seconds*.9
            fresh=call('read')
            assert bool(fresh.get('observation',{}).get('matched'))==matched
            assert fresh['lines'][sibling]['profile']=='MegaFon_ru'
            assert fresh['lines'][slot]['profile']==('VimpelCom_ru' if matched else 'Unknown' if mode=='generic' else 'CTM_mo')
            if mode=='generic':
                assert not fresh['handle'] and not any(l['usable'] for l in fresh['lines'].values())
                assert all(l['identified'] for l in fresh['lines'].values())
                assert 'общий пакет' in fresh['lines'][slot]['status'],fresh['lines'][slot]['status']
            assert len(phone.sent_selectors)==2 and phone.restarts==2
            assert core.load_baseline(before)==baseline
            if not matched:assert 'не подтверждена' in fresh['lines'][slot].get('history','')
            events=dict(slot=slot,mode=mode,status=response['status'],seconds=round(elapsed,3),reads=turns,
                        sends=phone.resets,phases=list(dict.fromkeys(phases)),message=response['message'],
                        cpu=round(cpu,3),poll=poll,intervals=intervals,ticks=ticks)
        privacy_check(home,[phone.udid,home.name,owner.imsi,owner.iccid,other.imsi,other.iccid],captures,slot+' '+mode)
        print('RESULT',json.dumps(events,ensure_ascii=False),flush=True)


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--cache',type=Path,required=True)
    parser.add_argument('--profiles',type=Path,required=True)
    parser.add_argument('--slot',choices=('kOne','kTwo'))
    parser.add_argument('--full-window',action='store_true')
    parser.add_argument('--mode',choices=('native','late','stale','same-number','generic','catalog-loss'))
    args=parser.parse_args()
    assert __debug__ and args.cache.resolve()==args.cache.absolute()
    assert (args.cache/'indexes').is_dir()and not any(p.is_symlink()or p.is_junction()for p in args.cache.rglob('*'))
    assert Path(core.__file__).resolve().is_relative_to(ROOT/'engine/lib')
    sys.path.append(str(ROOT.parent))
    for slot in ([args.slot] if args.slot else ['kTwo','kOne']):
        for mode in ([args.mode] if args.mode else ['stale','native','late','same-number','generic']):
            exercise(args.cache,args.profiles,slot,mode,core.VERIFY_TIMEOUT if args.full_window else 1.3)


if __name__=='__main__':
    main()
