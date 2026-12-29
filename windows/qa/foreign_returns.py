"""Two-SIM regional warnings and saved package restore, entirely offline on a fake USB link."""
import argparse
import json
from pathlib import Path
import shutil
import sys
import tempfile

from reconnect_virtual import ROOT, Request, attached_runtime, core, op, privacy_check


def exercise(cache,profiles,slot,mode,wire):
    from legacy_fixtures.fake_phone import FakePhone, Sim
    sibling='kTwo' if slot=='kOne' else 'kOne'
    phone=FakePhone(sorted([
        Sim(slot,'901980000000001','8970000000000000011','901','98','com.apple.MobiCom_mn','74.5.1'),
        Sim(sibling,'250020000000002','8970020000000000022','250','02','com.apple.MegaFon_ru','74.5'),
    ],key=lambda s:s.slot),product='iPhone18,4',hardware='D23AP',ios='27.4',build='24D5036l')
    cards={s.slot:s for s in phone.sims}
    def observed():
        return {k:[s.bundle.removeprefix('com.apple.'),s.version] for k,s in cards.items()}
    original=observed()
    planned={slot:['CTM_mo','74.5.1'],sibling:['MTN_cy','74.5.1']}
    with tempfile.TemporaryDirectory(prefix='regional-qa-') as name:
        home=Path(name).resolve()
        captures=[]
        events=[]
        shutil.copytree(cache,home/'cdn')
        with attached_runtime(home,profiles,phone):
            ws=op.Workspace()
            intervened={}
            def call(method,expected=None,**fields):
                def out(event):
                    captures.append(json.dumps(event,ensure_ascii=False))
                    if event['type']!='confirm':
                        return
                    events.append(event)
                    kind=event['kindName']
                    assert kind in ('FOREIGN','INSTALL','RESTORE') and event['targets']==expected,kind
                    assert not event['servers'] if kind=='FOREIGN' else event['servers'].keys()==expected.keys()
                    approve=mode!=method+('-region' if kind=='FOREIGN' else '-choice')
                    if kind=='RESTORE' and mode=='restore-shift':
                        line,=[r for r in ws.engine.snapshot['lines'] if r['slot']==slot]
                        receipt=core.baseline_path(line)
                        assert receipt.resolve().is_relative_to(home)
                        data=core.read_private_receipt(receipt)
                        data['original']=dict(data['original'],bundle_version='75.1')
                        core.write_receipt(receipt,data)
                        intervened[receipt]=receipt.read_bytes()
                    req.reply(event['nonce'],approve)
                    # A second event from another control must not change the answer.
                    req.reply(event['nonce'],not approve)
                req=Request(1,method,ws,out)
                response=req.execute(fields)
                captures.append(json.dumps(response,ensure_ascii=False))
                if method=='restore' and mode in ('pending','restore-shift'):
                    if mode=='restore-shift':
                        print('SHIFT',slot,response['success'],len(phone.sent_selectors)-before,flush=True)
                    assert not response['success']
                    return dict(status='blocked',error=response['message'],code=response['code'])
                assert response['success'],(method,response.get('code'),response.get('message'))
                return response['data']

            initial=call('read')
            assert initial['ready'] and initial['handle']
            def inventory():
                from unittest.mock import patch
                def files():
                    root=home
                    return {x.relative_to(root):x.read_bytes() for x in root.rglob('*') if x.is_file()
                            and x.relative_to(root).parts[0] in ('baselines','bindings','recovery','packages','evidence')}
                saved=files()
                before=(observed(),len(events),len(phone.sent_selectors),phone.restarts,phone.resets)
                previous=ws.handle
                with patch.object(core,'prepare_package',side_effect=AssertionError('unexpected preparation')), \
                     patch.object(core,'_recover_recovery_commit',side_effect=AssertionError('unexpected repair')):
                    report=call('return_files',handle=ws.handle)
                assert saved==files()
                assert before==(observed(),len(events),len(phone.sent_selectors),phone.restarts,phone.resets)
                assert previous==ws.handle and not ws.pending and not ws.observation
                assert set(report)=={'lines'} and set(report['lines'])==set(cards)
                print('FILES',json.dumps(report,ensure_ascii=False),flush=True)
                return report['lines']
            if mode=='return-files':
                assert all(x['baseline']['state']=='missing' for x in inventory().values())
            choices={}
            for key,ident in planned.items():
                target,=[p for p in initial['rows'] if [p['name'],p['version']]==ident and p['state']=='saved']
                assert target['eligible'] and target['original']
                choices[key]=target['key']
            for method,expected,fields,word in (
                ('bind',planned,dict(choices=choices),'INSTALL'),
                ('restore',original,dict(slots=['kTwo','kOne']),'RESTORE'),
            ):
                pos=len(events)
                before=len(phone.sent_selectors)
                previous=observed()
                if mode=='package-loss' and method=='restore':
                    from tools.install_prepared_pair import package_path
                    rows={r['slot']:r for r in ws.engine.snapshot['lines']}
                    def local_file(which):
                        row=rows[which]
                        _,directory=core.cached_rollback_package(row,core.load_baseline(row))
                        entry=core.package_entry_for(core.load_manifest(directory),'forward')
                        dest=package_path(directory,entry['file'])
                        assert dest.resolve().is_relative_to(home)
                        return dest
                    path,neighbour=local_file(slot),local_file(sibling)
                    healthy,other=path.read_bytes(),neighbour.read_bytes()
                    assert path!=neighbour and healthy!=other
                    changed=bytearray(healthy)
                    changed[len(changed)//2]^=127
                    states=[]
                    for content in (healthy,changed,None,other,b'',healthy):
                        if content is None:path.unlink()
                        else:path.write_bytes(content)
                        records=inventory()
                        assert records[slot]['baseline']['state']=='record'
                        package=records[slot]['package']
                        states.append(package['state'])
                        if content!=healthy:assert set(package)=={'state'}
                        assert records[sibling]['package']['state']=='prepared'
                        assert neighbour.read_bytes()==other
                    print('LOSS',slot,states,flush=True)
                    assert states==['prepared']+['unconfirmed']*4+['prepared']
                    assert not events[pos:] and observed()==previous
                if mode=='record' and method=='restore':
                    lines={r['slot']:r for r in ws.engine.snapshot['lines']}
                    path=core.baseline_path(lines[slot])
                    second=core.baseline_path(lines[sibling])
                    healthy,other=path.read_bytes(),second.read_bytes()
                    generic=json.loads(healthy)
                    generic['original']['bundle_identifier']='com.apple.Unknown'
                    trials=[('saved',healthy),('unreadable',b'{'),('unreadable',other),
                            ('incomplete',json.dumps(generic).encode()),('saved',healthy)]
                    seen=[]
                    for desired,payload in trials:
                        path.write_bytes(payload)
                        reread=call('read')
                        current=reread['lines'][slot]
                        companion=reread['lines'][sibling]
                        observed_files=inventory()
                        fact=observed_files[slot]
                        assert observed_files[sibling]['package']['state']=='prepared'
                        assert fact['baseline']['state']=={'saved':'record','unreadable':'unreadable',
                                                           'incomplete':'general'}[desired]
                        if desired=='saved':
                            assert fact['package']['state']=='prepared'
                            assert [fact['baseline'][a] for a in ('name','version')]==original[slot]
                        else:
                            assert fact['package']=={'state':'unchecked'} and set(fact['baseline'])=={'state'}
                        assert reread['ready'] and current['historyState']=='match'
                        assert path.read_bytes()==payload and second.read_bytes()==other
                        assert not phone.resets and observed()==previous and len(phone.sent_selectors)==before
                        seen.append((current.get('baselineState'),companion.get('baselineState')))
                        assert bool(current.get('baseline_profile'))==(desired in ('saved','incomplete'))
                    print('RECORDS',slot,initial['lines'][slot].get('baselineState'),seen,flush=True)
                    assert not events[pos:] and seen==[(desired,'saved') for desired,_ in trials]
                    assert all(line['baselineState']=='missing' for line in initial['lines'].values())
                    break
                if mode=='pending' and method=='restore':
                    row,=[r for r in ws.engine.snapshot['lines'] if r['slot']==slot]
                    assert core.cached_rollback_package(row,core.load_baseline(row)) is not None
                    assert core.save_binding(row,core.BINDING_PENDING,row,row,required=True,device=ws.engine.snapshot)
                    assert core.has_unresolved_attempt(row)
                    readback=call('read')
                    assert readback['ready'] and 'не подтверждена' in readback['lines'][slot]['history']
                    # A binding attempt and a pending rollback point are different records.
                    files=inventory()
                    assert all(f['package']['state']=='prepared' and f['point']['state']=='absent'
                               for f in files.values())
                history=[core.load_binding(row) for row in ws.engine.snapshot['lines']]
                result=call(method,expected,handle=ws.handle,**fields)
                kinds=[event['kindName'] for event in events[pos:]]
                print('PLAN',slot,mode,method,kinds,result['status'],len(phone.sent_selectors)-before,flush=True)
                if mode=='restore-shift' and method=='restore':
                    assert kinds==['FOREIGN',word] and result['status']=='blocked'
                    assert 'возврата' in result['error'] and len(intervened)==1,result['error']
                    assert len(phone.sent_selectors)==before and observed()==previous
                    assert all(p.read_bytes()==b for p,b in intervened.items())
                    assert not phone.resets and ws.observation is None
                    assert not ws.handle and call('read')['ready']
                    assert history==[core.load_binding(row) for row in ws.engine.snapshot['lines']]
                    break
                if mode=='pending' and method=='restore':
                    assert result['status']=='blocked'
                    print('BLOCKED',result['code'],result['error'][:110],flush=True)
                    assert len(phone.sent_selectors)==before and observed()==previous
                    assert not phone.resets and ws.observation is None
                    assert not ws.handle and call('read')['ready']
                    assert history==[core.load_binding(row) for row in ws.engine.snapshot['lines']]
                    assert not kinds and 'не подтверждена' in result['error']
                    break
                if mode in (method+'-region',method+'-choice'):
                    assert kinds==(['FOREIGN'] if mode.endswith('-region') else ['FOREIGN',word])
                    assert result['status']=='cancelled' and 'token' not in result
                    assert not ws.handle and ws.observation is None and not phone.resets
                    assert len(phone.sent_selectors)==before and observed()==previous
                    reread=call('read')
                    assert reread['ready'] and not reread.get('observation')
                    assert history==[core.load_binding(row) for row in ws.engine.snapshot['lines']]
                    break
                assert kinds==['FOREIGN',word] and result['status']=='reported'
                assert sorted(phone.sent_selectors[before:])==sorted(s.selector for s in cards.values())
                again=call('read')
                assert again['ready'] and again['observation']['matched'] and observed()==expected
                if mode=='return-files':
                    for current,item in inventory().items():
                        assert set(item)=={'baseline','package','point'}
                        assert item['baseline']==dict(state='record',name=original[current][0],version=original[current][1])
                        assert item['package']==dict(state='prepared',name=original[current][0],version=original[current][1])
                        assert item['point']==dict(state='absent')
                assert not phone.resets
                for row in ws.engine.snapshot['lines']:
                    baseline=core.load_baseline(row)
                    assert [baseline['bundle_identifier'].removeprefix('com.apple.'),baseline['bundle_version']]==original[row['slot']]
                    assert core.load_binding(row)['status']==core.BINDING_BOUND
                # This fake defines "user_active" as differing from its initial
                # pair. Matching that pair is not proof of binding deletion.
                assert all(s.user_active==(method=='bind') for s in cards.values())
            assert len({ev['nonce'] for ev in events})==len(events)
            privacy_check(home,[phone.udid,home.name]+[v for s in cards.values() for v in (s.imsi,s.iccid)],captures,slot+' '+mode)
            wire.extend(json.dumps(ev,ensure_ascii=False) for ev in events)


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--cache',type=Path,required=True)
    parser.add_argument('--profiles',type=Path,required=True)
    parser.add_argument('--slot',choices=['kOne','kTwo'])
    parser.add_argument('--mode',choices=['normal','declines','pending','record','return-files','package-loss','restore-shift'])
    parser.add_argument('--wire',type=Path)
    args=parser.parse_args()
    assert __debug__ and args.cache.resolve()==args.cache.absolute()
    assert (args.cache/'indexes').is_dir()and not any(p.is_symlink()or p.is_junction()for p in args.cache.rglob('*'))
    assert Path(core.__file__).resolve().is_relative_to(ROOT/'engine/lib')
    sys.path.append(str(ROOT.parent))
    wire=[]
    for slot in ([args.slot] if args.slot else ['kOne','kTwo']):
        for mode in (['bind-region','bind-choice','restore-region','restore-choice']
                     if args.mode=='declines' else [args.mode or 'normal']):
            exercise(args.cache,args.profiles,slot,mode,wire)
    if args.wire:
        with args.wire.open('x',encoding='utf-8') as f:
            f.write('\n'.join(wire)+'\n')


if __name__=='__main__':
    main()
