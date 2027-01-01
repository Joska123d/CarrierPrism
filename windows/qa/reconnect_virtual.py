"""Offline integration using upstream's synthetic iPhone transport and a test catalog.
Only the mock is loaded from the original tree. Engine and IPC come from this checkout.
The isolated test cache must match the chosen model and build. No physical device is used.
"""
import argparse
from contextlib import contextmanager
import json
import os
from pathlib import Path
import shutil
import sys
import tempfile
from unittest.mock import patch
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT / "engine"), str(ROOT / "engine/lib")]
os.environ.update(USBMUXD_SOCKET_ADDRESS="127.0.0.1:0", CARRIER_CDN_OFFLINE="1")
import carrier_app as core
from carrier_cdn import integration
import cs_operations as op
from cs_service import Request
from pymobiledevice3.services.installation_proxy import InstallationProxyService as WireReceiver


@contextmanager
def attached_runtime(home,profiles,phone):
    """Use the production workspace with only a temporary data tree and synthetic USB."""
    cache=home / "cdn"
    with ZipFile(profiles) as catalog:
        assert len(catalog.namelist()) == 161 and not catalog.testzip()
        assert all((home / "Profiles" / f).resolve().is_relative_to(home / "Profiles") for f in catalog.namelist())
        catalog.extractall(home / "Profiles")
    settings = {k: str(home) for k in ("HOME", "USERPROFILE", "LOCALAPPDATA", "APPDATA")}
    settings.update(CARRIER_CDN_DISABLE="0", CARRIER_CDN_OFFLINE="1", CARRIER_CDN_BUNDLE_ROOT="",
                    CARRIER_CDN_INDEX_ROOT=str(cache / "indexes"), CARRIER_CDN_CACHE_ROOT=str(cache),
                    CARRIER_CDN_METADATA_ROOT=str(cache / "metadata"))
    # The shared legacy fixture predates the PID field in our trace checks.
    # Model the pymobiledevice3 SyslogEntry without editing that fixture.
    def trace(lockdown):
        relay = phone.os_trace(lockdown)
        original_syslog = relay.syslog
        async def entries(pid=-1, **kwargs):
            assert pid == 104
            async for entry in original_syslog(pid=pid, **kwargs):
                entry.pid = 104
                yield entry
        relay.syslog = entries
        return relay
    with patch.dict(os.environ, settings), patch.object(sys, "_carrier_home", home, create=True), \
            patch.object(core, "program_root", return_value=home), \
            patch.multiple(core, POLL_INTERVAL=.035, REBOOT_DOWN_TIMEOUT=.42, VERIFY_TIMEOUT=1.25,
                           RECONNECT_TIMEOUT=1.4, AFTER_SEND_TIMEOUT=1.4, RESET_LOG_WAIT=.7, RESET_LOG_SETTLE=.03), \
            phone.attached(), patch("pymobiledevice3.services.os_trace.OsTraceService", trace), \
            patch.object(op, "read_usb_ids", return_value=(phone.udid,)):
        integration.reset_provider()
        core.bundle_settings.cache_clear()
        assert integration.provider().offline and integration.provider().index_root == cache / "indexes"
        yield


def previous_entry(previous, cache, phone):
    """Keep the original fixture immutable and reject ambiguous or mixed inputs."""
    from carrier_cdn.util import board_component
    pattern = f"{phone.product}/*/{board_component(phone.hardware)}/*/MobiCom_mn.bundle.entry"
    entries = [p for p in previous.glob(pattern) if p.parents[2].name != phone.build
               and (p / 'MobiCom_mn.bundle').is_dir()]
    if len(entries) != 1:
        raise ValueError('Provide exactly one previous test package for the same product and board')
    donor = entries[0]
    target = cache / donor.relative_to(previous)

    def content(root):
        if root.resolve() != root.absolute() or not root.is_dir():
            raise ValueError('Unexpected fixture path')
        files = {}
        for path in root.rglob('*'):
            if path.is_symlink() or path.is_junction():
                raise ValueError('Link in virtual package')
            files[path.relative_to(root)] = None if path.is_dir() else path.read_bytes()
        return files

    original = content(donor)
    if not target.exists():
        shutil.copytree(donor, target)
    if content(target) != original:
        raise ValueError('Conflicting previous package in the isolated test cache')
    return target


def exercise(home, test_cache, profiles, phone, mode, target_version, previous=None, wire_frames=None):
    cache = home / "cdn"
    shutil.copytree(test_cache, cache)
    if mode in ('resetNoRecord','resetSameId'):
        # A pre-existing assignment is represented only inside the fake phone.
        # The reader must not infer the creator or the existence of an assignment.
        phone.sims[0].user_active=True
        if mode=='resetNoRecord':
            phone.sims[0].bundle='com.apple.MobiCom_mn'
    if mode.startswith('update'):
        assert previous and previous.is_dir()
        entry=previous_entry(previous,cache,phone)
        for sim in phone.sims:
            sim.bundle='com.apple.MobiCom_mn'
            sim.version=entry.parent.name
            sim.user_active=True
    with attached_runtime(home,profiles,phone):
        ws = op.Workspace()
        notices = []
        drift_before = mode in ("beforeSibling", "beforeVersion", "beforeRemoval", "beforeCard", "beforeSkipped")
        single = mode in ("first", "second", "sibling", "otherVersion") or drift_before
        slot = "kTwo" if mode in ("second", "otherVersion") else "kOne"
        other = "kOne" if slot == "kTwo" else "kTwo"
        sends = 1 if single else 2
        picked_names = ["MTN_cy" if mode == "split" else "MobiCom_mn", "MobiCom_mn"]
        first_host = "es.epic.com.cy" if mode == "split" and target_version != "73.0" else "Не указан"
        declines=mode in ('updateDecline','updateDeclineHeld')
        changed_while_open=mode in ('updateRetryDrift','updateRetryProof','updateRetryMissing')
        point_change=mode.startswith('updatePoint')
        retry_dialog=declines or changed_while_open or mode in ('updateRetryAccept','updatePointRetry')
        decisions=[]
        def call(name, **kwargs):
            def out(event):
                if wire_frames is not None:
                    wire_frames.append(json.dumps(event,ensure_ascii=False))
                if event["type"] == "confirm":
                    decisions.append(event["kindName"])
                    if mode.startswith('returnGuard'):
                        if event["kindName"]==("RETRY" if mode.endswith("Retry") else "INSTALL") and not mode.endswith(("Later","Second","Clean")):
                            lose_return()
                    if event["kindName"] == "INSTALL":
                        hosts = {slot: "Не указан"} if single else {"kOne": first_host, "kTwo": "Не указан"}
                        assert event["servers"] == hosts and event["targets"].keys()==hosts.keys(), event["servers"]
                    if event["kindName"] == "RESET":
                        assert not event["servers"]
                    if drift_before:
                        companion = next(s for s in phone.sims if s.slot == other)
                        if mode == "beforeSibling":
                            companion.bundle = "com.apple.Vodafone_ro"
                        elif mode in ("beforeVersion","beforeSkipped"):
                            companion.version = "72.1"
                        elif mode == "beforeRemoval":
                            phone.sims.remove(companion)
                        else:
                            companion.iccid = "89" + "4"*17
                    req.reply(event["nonce"],not (declines and event["kindName"]=="RETRY"))
                if event["type"] == "reconnect":
                    notices.append(event["phase"])
                    if mode == "stop" and event["phase"] == "boot":
                        req.cancel()
            req = Request(1, name, ws, out)
            result = req.execute(kwargs)
            # Do not let a failed fixture assertion masquerade as an expected
            # transport failure in one of the negative scenarios.
            assert 'AssertionError' not in str(result.get('message','')), (mode, name, 'assertion inside request')
            if wire_frames is not None:
                wire_frames.append(json.dumps(result,ensure_ascii=False))
            if name=='apply' and mode=='updateRoundResume' and len(phone.sent_selectors)==3:
                assert req.transfer_attempted and not result['success'], result.get('code')
                return result
            if name=='apply' and mode.startswith('updateHistory'):
                assert req.transfer_attempted==bool(phone.sent_selectors)
                return result
            if name=='apply' and point_change:
                assert req.transfer_attempted==bool(phone.sent_selectors)
                return result
            if name=='apply' and changed_while_open:
                assert not req.transfer_attempted and not phone.sent_selectors, 'data changed but sent'
                assert not result['success'] and result['code']=='not-sent',result
                return result
            if name=='apply' and declines:
                assert not req.transfer_attempted and req.refused
                assert result['success'],result
                return result['data']
            if name=='apply' and mode in ('updateChanged','updateAttempt','updateOwner'):
                assert req.transfer_attempted
                assert not result['success'] or result['data']['status']=='unconfirmed', result
                return result
            if name=='apply' and mode.startswith(('rollbackGap','rollbackPair')):
                assert req.transfer_attempted==(len(phone.sent_selectors)>2)
                return result
            if name == 'apply' and mode.startswith('between'):
                assert req.transfer_attempted is True
                assert not result['success'], result
                assert result["code"] == 'unknown', result
                return result
            if name=='reset' and mode=='resetTrustRead':
                assert result['success'] and not req.transfer_attempted, result
                return result['data']
            if name in ("bind", "reset") and phone.sent_selectors:
                assert req.transfer_attempted is True, "Missing transfer marker"
            if name=="bind" and mode.startswith('returnGuard'):
                assert req.transfer_attempted==bool(phone.sent_selectors)
                return result
            if (drift_before or mode in ('stalePlan','wrongDialog')) and name == "bind":
                assert not phone.sent_selectors and not phone.restarts, "Transfer started with stale consent"
                assert not ws.handle and not ws.pending and not ws.observation
                assert not result["success"] and ("SIM" in result["message"] or "пакет" in result["message"]), result
                assert all(sim.iccid not in result["message"] for sim in phone.sims)
                assert result["code"] == "not-sent" and "не отправлялись" in result["message"], result
                return result
            assert result["success"], (name, result.get("code"), result.get("message"))
            return result["data"]
        phone.absent_after_restart = 2
        pre = call("read")
        assert pre["ready"] and len(pre["lines"]) == 2, pre.get("warning")
        if mode=='versionGap':
            names=['com.apple.Telia_dk']*2
            rows=[dict(identifier=name,version=ver)for name,ver in zip(names,('68.0','73.0'))]
            line=dict(bundle_identifier=names[0],bundle_version='')
            assert sum(core.is_active_row(row,line)for row in rows)==0
            for invalid in (None, '', '0', '0.0', ' ', 'Unknown', '73.0 ', 73):
                assert not core.is_active_row(dict(rows[0],version=invalid),dict(line,bundle_version=invalid))
            for invalid in (None, '', 'com.apple.Unknown','com.apple.Carrier','com.apple.None','com.apple.Null'):
                assert not core.is_active_row(dict(rows[0],identifier=invalid),dict(line,bundle_identifier=invalid,bundle_version='68.0'))
            assert [core.is_active_row(row,dict(line,bundle_version='73.0'))for row in rows]==[False,True]
            assert not core.is_active_row(rows[1],dict(line,bundle_version='73.0.0'))
            from gui_backend import active_choices,identity
            a=dict(rows[1],path='app');b=dict(rows[1],path='firmware')
            exact={'kOne':dict(line,bundle_version='73.0'),'kTwo':line}
            assert active_choices(core,[a],exact)=={'kOne':identity(a)}
            assert active_choices(core,[a,b],exact)=={}
            phone.sims[0].version=''
            fresh=call('read')
            assert not fresh['lines']['kOne']['version']
            assert not any('Активен' in row['notes'].get('kOne','')for row in fresh['rows'])
            assert not fresh['handle'] and not any(l['usable']for l in fresh['lines'].values())
            assert not phone.sent_selectors and not phone.restarts
            print('PASS versionGap no label for an incomplete identity, no write ticket')
            return
        if mode in ('resetNoRecord','resetSameId'):
            selected=pre['lines']['kOne']
            sibling=pre['lines']['kTwo']
            assert selected['catalogSource']=='firmware' and selected['catalogIdentifier']=='com.apple.Tele2_ru'
            assert selected['catalogVersion']==phone.sims[0].system[1]
            assert selected['catalogMatch']==('different' if mode=='resetNoRecord' else 'same')
            assert sibling['catalogMatch']=='same' and sibling['catalogIdentifier']=='com.apple.MegaFon_ru'
            assert all(not line.get('historyState') and line['baselineState']=='missing'
                       for line in (selected,sibling))
            assert not phone.sent_selectors and not phone.restarts and not decisions
            answer=call("reset",handle=pre['handle'],slots=['kOne'])
            fresh=call("read")
            assert answer['status']=='reported' and fresh['observation']['matched']
            assert decisions==['RESET'] and phone.sent_selectors==[phone.sims[0].selector] and phone.restarts==1
            assert fresh['lines']['kOne']['catalogMatch']=='same'
            assert fresh['lines']['kOne']['historyState']=='unbound'
            assert fresh['lines']['kTwo']==sibling
            print('PASS',mode,'catalog observation, no prior receipt, one approved reset, unchanged companion',flush=True)
            return
        if mode=='catalogBoards':
            for name in ('Tele2_ru','MegaFon_ru','MobiCom_mn','MTN_cy'):
                row=next(row for row in pre['rows'] if row['name']==name and row['state']=='saved')
                proof=row['deviceEvidence']
                assert set(proof)=={'scope','list','exact','conditions'}
                if name=='Tele2_ru':
                    assert not row['voiceModes']
                else:
                    assert row['voiceModes']==[dict(band='nb-swb',rate='5.9-24.4',
                        receive='0' if name=='MTN_cy' else None)]
                if name in ('MobiCom_mn','MTN_cy'):
                    assert proof['scope']=='board'
                else:
                    assert proof['list']=='outside' and proof['exact']
            assert all(not row.get('deviceEvidence') for row in pre['rows'] if row['state']=='error')
            assert not phone.sent_selectors and not phone.restarts
            print('PASS catalogBoards verified facts, live virtual USB view, no write',flush=True)
            return
        if mode.startswith('update'):
            if mode.startswith('updateHistory'):
                lines=ws.engine.snapshot['lines']
                second=next(row for row in lines if row['slot']=='kTwo')
                owner={k:ws.engine.snapshot[k] for k in ("udid","hardware","product","version","build")}
                donor=next(cache.rglob("MTN_cy.bundle"))
                history=core.recovery_dir(second)/'metadata.json'
                def other_point():
                    core.save_recovery_bundle(second,donor,"com.apple.MTN_cy",donor.parent.parent.name,metadata={"device":owner})
                if mode!='updateHistoryAppeared':other_point()
            offer=call('updates',handle=pre['handle'])
            slots=[x['slot'] for x in offer['choices']]
            assert slots==['kOne','kTwo'],offer.get('blockers')
            old=phone.sims[0].version
            lines=ws.engine.snapshot['lines']
            run=core.execute_plan
            held={}
            def change_history():
                assert history.resolve().is_relative_to(home)
                if mode=='updateHistoryAppeared':other_point()
                else:core.write_receipt(history,dict(core.read_private_receipt(history),origin='new point'))
                held['active']=history.read_bytes()
            if mode=='updateHistoryConsent':change_history()
            def damage():
                assert 'path' not in held
                second=next(row for row in lines if row['slot']=='kTwo')
                path=core.recovery_dir(second)/'pending-metadata.json'
                assert path.resolve().is_relative_to(home)
                if mode=='updatePointRemoved':
                    path=path.rename(home/'held-point.json')
                elif mode=='updatePointPackage':
                    archive,=held['return'].glob('*.ipcc')
                    assert archive.resolve().is_relative_to(home)
                    path=archive.rename(home/'held-return.ipcc')
                elif mode=='updatePointBaseline':
                    path=core.baseline_path(second)
                    assert path.resolve().is_relative_to(home)
                    path=path.rename(home/'held-baseline.json')
                else:
                    core.write_receipt(path,dict(core.read_private_receipt(path),preparation='e'*32))
                held['path'],held['bytes']=path,path.read_bytes()
            prepare,create,dispatch=core.prepare_package,core._reserve_receipt,core._dispatch
            def observe(profile,line):
                path=prepare(profile,line)
                if profile.get('key','').startswith('recovery-') and line['slot']=='kTwo':
                    held['return']=path
                return path
            def created(*args,**kwargs):
                p=create(*args,**kwargs)
                if mode=='updatePointLate':damage()
                return p
            async def sent(*args,**kwargs):
                result=await dispatch(*args,**kwargs)
                if mode=='updatePointSecond' and len(phone.sent_selectors)==1:damage()
                return result
            async def simulate(plan,**opts):
                if mode in ('updateHistoryPrepared','updateHistoryAppeared'):change_history()
                if mode.startswith('updateHistory'):
                    reply=await run(plan,**opts)
                    if mode=='updateHistorySent':change_history()
                    return reply
                if point_change:
                    if mode not in ('updatePointSecond','updatePointRetry','updatePointLate'):damage()
                    if not retry_dialog:return await run(plan,**opts)
                if retry_dialog:
                    import hashlib
                    pairs=[]
                    for line,profile,path in plan:
                        manifest=core.load_manifest(path)
                        entry=core.package_entry_for(manifest,'forward')
                        pairs.append((manifest['selector_sha256'],entry['sha256']))
                    key=hashlib.sha256(json.dumps(pairs,sort_keys=True).encode()).hexdigest()[:16]
                    marker=core.state_root()/('.'+key+'-install.once')
                    marker.write_bytes(b'earlier operation')
                    held['marker']=marker
                    if mode=='updateDeclineHeld':
                        record=home/'foreign-sample.json'
                        core.write_receipt(record,dict(format=1,status=core.BINDING_BOUND,
                            selector_sha256=core.selector_digest(lines[-1]),attempt='later',reason='install-verified'))
                        held['foreign']=record.read_bytes()
                result=await run(plan,**opts)
                if point_change:return result
                assert result is (core.WriteResult.CANCELLED if declines else core.WriteResult.PROFILE_REPORTED),result
                if mode=='updateChanged':
                    path=core.recovery_dir(lines[-1])/'pending-metadata.json'
                    core.write_receipt(path,dict(core.read_private_receipt(path),preparation='D'*32))
                if mode in ('updateAttempt','updateOwner'):
                    path=core.binding_path(lines[-1])
                    record=core.read_private_receipt(path)
                    if mode=='updateAttempt':record['attempt']='f'*32
                    if mode=='updateOwner':record['device_proof']='b'*64
                    core.write_receipt(path,record)
                return result
            def refuse(previous,items):
                if mode=='updateDeclineHeld':
                    # Mimic a conflicting, valid receipt arriving after the update started.
                    core.binding_path(lines[-1]).write_bytes(held['foreign'])
                answer=original_retry(previous,items)
                if mode=='updatePointRetry':damage()
                if changed_while_open:
                    assert answer
                    file=core.binding_path(lines[-1])
                    record=core.read_private_receipt(file)
                    if mode=='updateRetryMissing':
                        file.rename(home/'held.json')
                    else:
                        if mode=='updateRetryProof':record['device_proof']='b'*64
                        else:record['attempt']='f'*32
                        core.write_receipt(file,record)
                        held['foreign']=file.read_bytes()
                return answer
            original_retry=core.confirm_retry
            with patch.object(core,'execute_plan',simulate),patch.object(core,'confirm_retry',refuse),\
                    patch.object(core,'prepare_package',observe),patch.object(core,'_reserve_receipt',created),\
                    patch.object(core,'_dispatch',sent):
                result=call('apply',handle=ws.handle,ticket=offer['ticket'],slots=slots)
            if mode.startswith('updateHistory'):
                info=result.get('data') or result
                print('HISTORY',mode,len(phone.sent_selectors),phone.restarts,info.get('status',info.get('code')),flush=True)
                if mode=='updateHistoryOK':
                    assert len(phone.sent_selectors)==2 and phone.restarts==1 and info['status']=='reported'
                    assert all(core.load_recovery_bundle(line)['version']==old for line in lines)
                    assert list((history.parent/'archive').glob('*/carrier.plist'))
                else:
                    assert not result['success'] or info['status']=='unconfirmed'
                    assert history.read_bytes()==held['active']
                    assert not list((history.parent/'archive').glob('*'))
                    if mode=='updateHistorySent':
                        assert len(phone.sent_selectors)==2 and phone.restarts==1
                        assert all(core.load_pending_recovery_bundle(line) for line in lines)
                    else:
                        assert not phone.sent_selectors and not phone.restarts and not any(core.load_binding(r) for r in lines)
                print("PASS",mode,flush=True)
                return
            if point_change:
                info=result.get('data') or result
                print('POINT',mode,decisions,len(phone.sent_selectors),phone.restarts,info.get('code',info.get('status')),flush=True)
                assert held['path'].read_bytes()==held['bytes']
                assert not ws.observation and not core.load_binding(lines[-1])
                if mode=='updatePointSecond':
                    assert len(phone.sent_selectors)==phone.restarts==1 and phone.sent_selectors==[phone.sims[0].selector]
                    assert not result['success'] or info['status']=='unconfirmed',result
                else:
                    assert not result['success'] and info['code']=='not-sent' and 'SIM 2' in info['message'],info
                    assert not phone.sent_selectors and not phone.restarts and not core.load_binding(lines[0])
                if mode=='updatePointRetry':
                    assert decisions==['UPDATE','RETRY'] and held['marker'].read_bytes()==b'earlier operation'
                else:assert decisions==['UPDATE']
                print('PASS',mode,flush=True)
                return
            if changed_while_open:
                assert decisions==['UPDATE','RETRY'] and not phone.restarts
                assert held['marker'].read_bytes()==b'earlier operation'
                assert not core.load_binding(lines[0])
                file=core.binding_path(lines[-1])
                if mode=='updateRetryMissing':assert not file.exists()
                else:assert file.read_bytes()==held['foreign']
                assert all(core.load_pending_recovery_bundle(line) for line in lines)
                print('PASS',mode,'drift before first send, other record and marker preserved',flush=True)
                return
            if declines:
                assert decisions==['UPDATE','RETRY'],decisions
                assert not phone.sent_selectors and not phone.restarts
                assert held['marker'].read_bytes()==b'earlier operation'
                if mode=='updateDecline':
                    assert not any(core.load_pending_recovery_bundle(line) for line in lines),'unused draft still visible'
                    assert not any(core.load_binding(line) for line in lines)
                    assert result['status']=='cancelled',result
                else:
                    assert core.binding_path(lines[-1]).read_bytes()==held['foreign']
                    assert all(core.load_pending_recovery_bundle(line) for line in lines)
                    assert result['status']=='unconfirmed',result
                print('PASS',mode,'two prompts, no transfer or restart, previous operation intact',flush=True)
                return
            assert len(phone.sent_selectors)==2 and phone.restarts==1
            assert all(sim.version==target_version for sim in phone.sims)
            for line in lines:
                active=core.load_recovery_bundle(line)
                saved=core.load_pending_recovery_bundle(line)
                point=active or saved
                assert point['format']==2 and set(point['device'])=={'proof'}
                assert len(point['target']['digest'])==64
                assert phone.udid not in json.dumps(point)
                if mode.startswith('updateRound') or mode in ('updateBoth','updateRetryAccept'):
                    assert active and active['version']==old and not saved
                else:
                    assert not active and saved and saved['version']==old
            if mode.startswith('updateRound') or mode in ('updateBoth','updateRetryAccept'):
                if mode=='updateRetryAccept':assert decisions==['UPDATE','RETRY']
                assert result['status']=='reported'
                assert call('read')['observation']['matched']
            if mode.startswith('updateRound'):
                picked={'updateRoundBoth':['kTwo','kOne'],'updateRoundSecond':['kTwo']}.get(mode,['kOne'])
                records={core.recovery_dir(line)/'metadata.json' for line in lines}
                original={p:p.read_bytes() for p in records}
                assert len(original)==2 and old!=target_version
                # Discard the workspace. Rollback must rely on the committed
                # receipts, not on the pending plan or the preceding read.
                ws=op.Workspace()
                assert call('read')['ready']
                offer=call('rollback',handle=ws.handle)
                assert [row['slot'] for row in offer['choices']]==slots and not offer['blockers'],offer.get('blockers')
                assert not any(row['resume'] for row in offer['choices'])
                if mode=='updateRoundResume':
                    async def interrupt(plan,**opts):
                        assert opts['operation']=='rollback-bindings'
                        raise core.BuildError('Проверка прерывания после RESET')
                    with patch.object(core,'execute_plan',interrupt):
                        stopped=call('apply',handle=ws.handle,ticket=offer['ticket'],slots=picked)
                    assert not stopped['success'] and phone.resets==1 and phone.restarts==2
                    ws=op.Workspace()
                    assert call('read')['ready']
                    offer=call('rollback',handle=ws.handle)
                    assert {r['slot']:r['resume'] for r in offer['choices']}=={'kOne':True,'kTwo':False}
                answer=call('apply',handle=ws.handle,ticket=offer['ticket'],slots=picked)
                print('RETURN',mode,answer['status'],len(phone.sent_selectors),phone.resets,
                      phone.restarts,[s.version for s in phone.sims],decisions,flush=True)
                assert answer['status']=='reported' and call('read')['observation']['matched']
                assert decisions==['UPDATE','ROLLBACK']+['ROLLBACK']*(mode=='updateRoundResume')
                assert phone.resets==len(picked) and phone.restarts==3
                assert len(phone.sent_selectors)==2+2*len(picked)
                for sim,line in zip(phone.sims,lines,strict=True):
                    restored=sim.slot in picked
                    assert sim.bundle=='com.apple.MobiCom_mn' and sim.version==(old if restored else target_version)
                    assert phone.sent_selectors.count(sim.selector)==(3 if restored else 1)
                    assert core.load_binding(line)['status']==core.BINDING_BOUND
                    assert core.load_recovery_bundle(line)['version']==old and not core.load_pending_recovery_bundle(line)
                ws=op.Workspace()
                assert call('read')['ready']
                check=call('rollback',handle=ws.handle)
                assert not check['blockers'] and {r['slot'] for r in check['choices']}==set(slots)-set(picked)
                assert bool(check['ticket'])==(len(picked)<2)
                assert all(p.read_bytes()==b for p,b in original.items())
            print('PASS',mode,'two checked points',old,'to',target_version,flush=True)
            return
        if mode=='prepareContext' or mode.startswith('pair'):
            line=ws.engine.snapshot['lines'][0]
            row=next(row for row in ws.engine.rows if row['identifier']=='com.apple.'+picked_names[0]
                     and row.get('version')==target_version)
            source=core.bundle_path(row['path'])
            # One locally stored snapshot with the same digest on multiple OS
            # versions. Exercise preparation only, no transfer or restart.
            from carrier_semantics import bundle_digest
            profile=dict(identifier=row['identifier'],version=target_version,key='demo',
                         path='snapshot',package_digest=bundle_digest(source))
            def prepare(state):
                return core._prepare_approved(profile,state,None,source,profile['package_digest'])
            first=prepare(line)
            if mode.startswith('pair'):
                exercise_pair(mode, home, phone, first, line)
                return
            assert prepare(line)==first
            from hashlib import sha256
            # Prior portable versions used a profile-only key.
            legacy='\0'.join(['snapshot',row['identifier'],target_version,'','','',profile['package_digest']])
            previous=first.parent.with_name('demo-'+sha256(legacy.encode()).hexdigest()[:12])
            first.parent.rename(previous)
            first=previous/first.name
            assert prepare(line)==first
            reuse=first.stat().st_mtime_ns
            old=core.load_manifest(first)
            other_state=dict(line,build='25A123',version='28.0')
            new=prepare(other_state)
            assert new!=first and first.parent!=new.parent and first.parent.parent==new.parent.parent
            assert prepare(other_state)==new and prepare(line)==first
            assert first.stat().st_mtime_ns==reuse
            assert old==core.load_manifest(first)
            assert prepare(dict(line,slot='kTwo'))==first
            second_model=prepare(dict(other_state,product='iPhone18,2',hardware='V54AP'))
            assert second_model not in (first,new) and second_model.parent!=new.parent
            core._require_manifest_target(core.load_manifest(new),other_state,required=True)
            # Broken historic manifest should trigger regeneration, not reuse.
            core.write_receipt(first/'manifest.json',dict(old,target=dict(old['target'],hardware='OTHER')))
            repaired=prepare(line)
            assert repaired!=first and (first/'manifest.json').exists()
            core._require_manifest_target(core.load_manifest(repaired),line,required=True)
            assert not phone.sent_selectors and not phone.restarts
            print("PASS prepareContext new simulated OS, SIM moved, stale target",flush=True)
            return
        targets = [next(row for row in pre["rows"] if row["name"] == name and row["version"] == target_version)
                   for name in picked_names]
        assert all(t["eligible"] and t["state"] == "saved" for t in targets)
        choice = {slot: row["key"] for slot, row in zip(("kOne", "kTwo"), targets, strict=True)}
        if mode.startswith('returnGuard'):
            lines=ws.engine.snapshot['lines']
            first,second=sorted(lines,key=lambda row:row['slot'])
            held={}
            def lose_return():
                assert not held.get("changed")
                path=core.baseline_path(second)
                assert path.resolve().is_relative_to(home)
                receipt=core.read_private_receipt(path)
                if mode.endswith("Mix"):
                    receipt["rollback"]=core.read_private_receipt(core.baseline_path(first))["rollback"]
                    core.write_receipt(path,receipt)
                    held['changed']=path
                elif mode.endswith("Lost"):
                    held['changed']=path.rename(path.with_suffix(".offline"))
                else:
                    folder=core.state_root()/receipt["rollback"]["package"]
                    assert folder.resolve().is_relative_to(home)
                    archive,=folder.glob('*.ipcc')
                    held['changed']=archive.rename(archive.with_suffix('.private.ipcc'))
                held['bytes']=held['changed'].read_bytes()
            reserve=core._reserve_receipt
            send=core._dispatch
            run=core.execute_plan
            def later(*args,**kw):
                result=reserve(*args,**kw)
                if mode.endswith("Later"):lose_return()
                return result
            async def between(*args,**kw):
                result=await send(*args,**kw)
                if mode.endswith("Second") and len(phone.sent_selectors)==1:lose_return()
                return result
            async def seed(plan,**opts):
                if mode.endswith("Retry"):
                    import hashlib
                    pairs=[]
                    for line,profile,path in plan:
                        manifest=core.load_manifest(path)
                        pairs.append((manifest["selector_sha256"],core.package_entry_for(manifest,'forward')['sha256']))
                    key=hashlib.sha256(json.dumps(pairs,sort_keys=True).encode()).hexdigest()[:16]
                    marker=core.state_root()/('.'+key+'-install.once')
                    marker.write_bytes(b'earlier operation')
                    held['marker']=marker
                return await run(plan,**opts)
            with patch.object(core,"_dispatch",between),patch.object(core,"_reserve_receipt",later),patch.object(core,"execute_plan",seed):
                result=call('bind',handle=pre['handle'],choices=choice)
            step=result.get('data') or result
            print('CONSENT',mode,decisions,len(phone.sent_selectors),phone.restarts,step.get('code',step.get('status')),step.get('message'),flush=True)
            if mode.endswith("Clean"):
                assert result['success'] and step['status']=='reported'
                assert len(phone.sent_selectors)==2 and phone.restarts==1
                assert call("read")['observation']['matched']
            else:
                assert held['changed'].read_bytes()==held['bytes'] and not ws.observation
                assert not core.load_binding(second)
                if mode.endswith("Second"):
                    assert len(phone.sent_selectors)==phone.restarts==1
                    assert phone.sent_selectors[0]==phone.sims[0].selector
                    assert core.load_binding(first)['status']==core.BINDING_BOUND
                    assert result['success'] and step['status']=='unconfirmed'
                    assert 'SIM 2' in step['message'] and 'возврат' in step['message']
                    assert step['returnIssue'] and "другой SIM" in step['message'] and "этой SIM пакет не отправлен" in step['message']
                else:
                    assert not phone.sent_selectors and not phone.restarts
                    assert not core.load_binding(first)
                    assert not result['success'] and result['code']=='not-sent'
                    assert 'SIM 2' in step['message'] and 'возврат' in step['message']
                    if mode.endswith('Retry'):
                        assert decisions==['INSTALL','RETRY'] and held['marker'].read_bytes()==b'earlier operation'
                    else:
                        assert decisions==['INSTALL'] and not list(core.state_root().glob(".*-install.once"))
            print("PASS",mode,flush=True)
            return
        if single:
            del choice[other]
            if mode == "beforeSkipped":
                choice[other] = next(row["key"] for row in pre["rows"] if row["name"] == "MegaFon_ru"
                                     and row["version"] == pre["lines"][other]["version"])
            picked_names[0 if other=="kOne" else 1]="Tele2_ru" if other=="kOne" else "MegaFon_ru"
            if mode in ("sibling", "otherVersion"):
                go_down = phone._go_down
                def drift():
                    go_down()
                    sibling = next(s for s in phone.sims if s.slot==other)
                    if mode == "sibling":
                        sibling.bundle="com.apple.Vodafone_ro"
                        picked_names[1]="Vodafone_ro"
                    else:
                        sibling.version="74.9"
                phone._go_down=drift
        if mode == "timeout":
            phone.absent_after_restart = 400
        if mode == "silent":
            phone.restart_mode = "silent"
        if mode == "delayed":
            phone.restart_delay = 2
        if mode in ("higher", "partial", "alias"):
            go_down = phone._go_down
            def disagree():
                go_down()
                for sim in phone.sims:
                    if mode == "partial" and sim.slot == "kOne":
                        continue
                    sim.version = target_version + ".0" if mode == "alias" else "99.1"
            phone._go_down = disagree
        if mode.startswith('wire'):
            from types import SimpleNamespace
            from unittest.mock import Mock
            from pymobiledevice3.exceptions import UserDeniedPairingError
            before=ws.engine.snapshot['lines']
            fake=phone.installation_proxy
            used=[]
            rejected=mode in ('wireReject','wireMasked')
            def proxy(lockdown):
                service=fake(lockdown)
                wrapped=service.install_from_bytes
                async def install(payload):
                    if used:
                        return await wrapped(payload)
                    used.append(True)
                    replies=[{'Status':'Installing'}]
                    if mode=='wireLost':
                        phone.behaviours=['ignore']
                    if not rejected:
                        await wrapped(payload)
                    replies.append({'Error':'InstallProhibited','ErrorDescription':'PRIVATE-UNMATCHED'}
                                   if rejected else {'Status':'Complete'} if mode=='wireComplete' else None)
                    async def recv():
                        if mode=='wireDenied':
                            raise UserDeniedPairingError('test')
                        return replies.pop(0)
                    receiver=SimpleNamespace(service=SimpleNamespace(recv_plist=recv),logger=Mock())
                    used.append(replies)
                    try:
                        await WireReceiver._watch_completion(receiver)
                    except Exception:
                        if mode=='wireMasked':
                            raise OSError('cleanup')
                        raise
                service.install_from_bytes=install
                return service
            def diagnostics(lockdown):
                service=phone.diagnostics(lockdown)
                async def denied():
                    raise UserDeniedPairingError('test')
                if mode=='wireRestartDenied':service.restart=denied
                return service
            with patch('pymobiledevice3.services.installation_proxy.InstallationProxyService',proxy), \
                    patch('pymobiledevice3.services.diagnostics.DiagnosticsService',diagnostics):
                result=call('bind',handle=pre['handle'],choices=choice)
            assert len(used)==2 and 'PRIVATE-UNMATCHED' not in str(result)
            if mode!='wireDenied':
                assert not used[-1], "the driver did not consume the fixture"
            first,second=[(core.load_binding(line) or {}).get('status') for line in before]
            assert len(set(phone.sent_selectors))==len(phone.sent_selectors)
            if mode=='wireDenied':
                assert result.get('trustDenied') and len(phone.sent_selectors)==1 and not phone.restarts,'continued despite refusal'
                assert first==core.BINDING_PENDING and second is None
            elif mode=='wireRestartDenied':
                assert result.get('trustDenied') and len(phone.sent_selectors)==2 and not phone.restarts
                assert not notices and first==second==core.BINDING_PENDING
            else:
                assert phone.restarts==1 and len(phone.sent_selectors)==(1 if rejected else 2)
                assert second==core.BINDING_BOUND
                if mode=='wireLost':
                    assert first==core.BINDING_PENDING and result['status']=='unconfirmed'
                    assert list(core.state_root().glob('.*-install.once'))
                elif rejected:
                    assert first is None and result['status']=='unconfirmed',(first,second,result['status'])
                else:
                    assert first==core.BINDING_BOUND and result['status']=='reported'
                    assert call('read')['observation']['matched']
            print('PASS',mode,'real library response parser, synthetic transport, sends',len(phone.sent_selectors),flush=True)
            return
        if mode in ('receiptFinal','receiptTransient','receiptInterrupted'):
            original=core.write_receipt
            failures=[]
            def refuse(path,record,*args,**kwargs):
                if str(path).endswith('install-result.json') and phone.sent_selectors:
                    phase=record.get('phase')
                    final=phase=='verified'
                    if (mode=='receiptFinal' and final or mode=='receiptTransient' and not failures and not final
                            or mode=='receiptInterrupted'):
                        failures.append(phase)
                        raise OSError('PRIVATE-RECEIPT-ERROR')
                return original(path,record,*args,**kwargs)
            with patch.object(core,'write_receipt',refuse):
                result=call('bind',handle=pre['handle'],choices=choice)
            assert failures and len(set(phone.sent_selectors))==len(phone.sent_selectors)==2 and phone.restarts==1
            assert 'PRIVATE-RECEIPT-ERROR' not in str(result) and phone.udid not in str(result)
            assert result['status']=='reported' and result.get('token') and not result.get('localIssue')
            assert result.get('receiptIssue') is True and 'квитанц' in result['message'], 'missing PC receipt warning'
            fresh=call('read')
            proof=fresh['observation']
            assert proof['token']==result['token'] and proof['matched'] and not proof['reason']
            assert len(phone.sent_selectors)==2 and phone.restarts==1
            assert 'receiptIssue' not in fresh
            print('PASS',mode,'warning and independent USB confirmation, no duplicate attempt')
            return
        if mode in ('afterAttempt','afterProof','afterMissing','afterEvidence','afterCheck'):
            line=ws.engine.snapshot['lines'][0]
            sibling=ws.engine.snapshot['lines'][1]
            binding=core.binding_path(line)
            proof=core.evidence_path(line)
            original=core._observe_restart
            save=core.record_verified_evidence
            held={}
            def change():
                saved=core.read_private_receipt(binding)
                if mode=='afterMissing':
                    binding.rename(home/'detached-binding.json')
                elif mode=='afterEvidence':
                    core.write_receipt(proof,dict(format=1,selector_sha256=core.selector_digest(line),
                        attempt='unrelated',phase=core.VERIFIED_PHASE,observed=core._identity(line)))
                else:
                    saved['device_proof' if mode=='afterProof' else 'attempt']='a'*64
                    core.write_receipt(binding,saved)
                for path in (binding,proof):
                    held[path]=path.read_bytes() if path.exists() else None
            async def back(*args,**kwargs):
                result=await original(*args,**kwargs)
                if mode!='afterCheck':change()
                return result
            def capture(state,*args,**kwargs):
                result=save(state,*args,**kwargs)
                if mode=='afterCheck' and core.selector_digest(state)==core.selector_digest(line):change()
                return result
            with patch.object(core,'_observe_restart',back),patch.object(core,'record_verified_evidence',capture):
                answer=call("bind",handle=pre["handle"],choices=choice)
            assert len(held)==2 and len(phone.sent_selectors)==2 and phone.restarts==1
            for path,prior in held.items():
                assert (path.read_bytes() if path.exists() else None)==prior,'conflicting receipt overwritten'
            assert core.load_binding(sibling)['status']==core.BINDING_BOUND
            assert answer['status']=='unconfirmed' and not ws.observation,answer
            assert answer.get("localIssue") and "SIM 1" in answer['message'] and "Data" in answer['message'], 'missing PC warning'
            assert "разблокируйте" not in answer['message'] and phone.udid not in answer['message']
            assert list(core.state_root().glob('.*-install.once'))
            print('PASS',mode,'other operation intact, sibling recorded, no retry',flush=True)
            return
        if mode == 'wrongDialog':
            confirm = core.confirm_plan
            def changed_dialog(plan, word, **kwargs):
                # Simulate the controller passing a stale display row.
                ws.engine.confirm_targets["kTwo"] = ('MTN_cy',target_version)
                return confirm(plan, word, **kwargs)
            with patch.object(core, "confirm_plan", changed_dialog):
                call("bind", handle=pre["handle"], choices=choice)
            print("PASS wrongDialog nothing transferred", flush=True)
            return
        if mode == 'stalePlan':
            run = core.execute_plan
            async def stale(plan, **kwargs):
                # The UI and the signed files are unchanged. Only the
                # in-memory plan drifted during the approval dialog.
                line, candidate, directory = plan[-1]
                changed = dict(candidate, version="99.42")
                return await run([*plan[:-1], (line, changed, directory)], **kwargs)
            with patch.object(core, "execute_plan", stale):
                call("bind", handle=pre["handle"], choices=choice)
            print("PASS stalePlan nothing transferred", flush=True)
            return
        if mode == 'trustSecond':
            from pymobiledevice3.exceptions import UserDeniedPairingError
            from unittest.mock import AsyncMock
            send = core.send_once
            denied = AsyncMock(side_effect=UserDeniedPairingError("test"))
            async def refuse(payload, **kwargs):
                if not phone.sent_selectors:
                    return await send(payload,**kwargs)
                with patch("pymobiledevice3.lockdown.create_using_usbmux",new=denied):
                    return await send(payload,**kwargs)
            with patch.object(core,"send_once",refuse):
                answer = call("bind",handle=pre["handle"],choices=choice)
            assert answer["trustDenied"] and answer["status"]=="unconfirmed"
            assert denied.await_count==1 and not phone.restarts and len(phone.sent_selectors)==1
            assert not ws.handle and not ws.observation
            print("PASS trustSecond denied once, no retry, no restart",flush=True)
            return
        answer = call("bind", handle=pre["handle"], choices=choice)
        if drift_before:
            print("PASS", mode, "halted before transfer and restart", flush=True)
            return
        assert len(phone.sent_selectors) == sends and len(set(phone.sent_selectors)) == sends
        if single:
            assert phone.sent_selectors[0]==next(s.selector for s in phone.sims if s.slot==slot)
        assert not ws.handle and not ws.selection
        assert notices[0] == "down" and notices[-1] == "end"
        recovery_mode = mode.startswith(('between','rollbackGap','rollbackPair')) or mode in ('rollback','cachedRestore','legacyRollback')
        success = single or recovery_mode or mode.startswith("reset") or mode in ("normal", "delayed", "split")
        assert answer["status"] == ("reported" if success else "unconfirmed"), answer
        if not success:
            assert "Прочитать по USB" in answer["message"] and not ws.observation
        if mode=="silent":
            assert "Отключение по USB не замечено" in answer["message"],answer
            assert all(slot in answer["message"] for slot in ("SIM 1","SIM 2")),answer
            assert "Дождитесь включения" not in answer["message"] and phone.restarts==0
        if mode in ("higher", "partial", "alias"):
            assert "ожидалась" in answer["message"] and "прочитана" in answer["message"], answer
            assert ("SIM 1" in answer["message"]) == (mode != "partial")
            assert "SIM 2" in answer["message"] and target_version in answer["message"]
            assert phone.restarts == 1
        phone.absent_now = 0
        fresh = call("read")
        names = [row["profile"] for row in fresh["lines"].values()]
        assert names == (["Tele2_ru", "MegaFon_ru"] if mode == "silent" else picked_names), names
        assert fresh["handle"] and fresh["handle"] != pre["handle"]
        if mode == 'cachedRestore':
            failures=[]
            for line in ws.engine.snapshot['lines']:
                path=core.baseline_path(line)
                data=core.read_private_receipt(path)
                original=data['original']
                attachment=data['rollback']
                root=core.state_root()
                relative=attachment['package']
                folder=root/relative
                assert core.cached_rollback_package(line,original)
                for field in ('product','version','build','hardware'):
                    if core.cached_rollback_package(dict(line,**{field:'changed'}),original):
                        failures.append(field)
                for field,value in [('package',str(folder)),('package','baselines/../'+relative),
                        ('channel','not a release'), ('catalog_build','00A111'),
                        ('bundle_identifier',original['bundle_identifier']+'x')]:
                    core.write_receipt(path,dict(data,rollback=dict(attachment,**{field:value})))
                    if core.cached_rollback_package(line,original):
                        failures.append(field)
                core.write_receipt(path,dict(data,rollback=dict(attachment,label='private text')))
                captured=core.cached_rollback_package(line,original)
                if captured and 'private text' in captured[0]['label']:
                    failures.append('label')
                core.write_receipt(path,data)
                assert core.cached_rollback_package(line,original)
            assert not failures,failures
            print("PASS cachedRestore both lines validated before choosing recovery",flush=True)
            return
        if mode in ("higher", "partial", "alias"):
            for row in ws.engine.snapshot["lines"]:
                binding = core.load_binding(row)
                wanted = core.BINDING_BOUND if mode == "partial" and row["slot"] == "kOne" else core.BINDING_PENDING
                assert binding and binding["status"] == wanted
        if success:
            proof=fresh["observation"]
            assert proof["token"] == answer["token"]
            if mode in ("sibling", "otherVersion"):
                assert not proof["matched"] and proof["reason"]=="companion-changed", proof
                assert "вне плана" in proof["details"] and " → " in proof["details"], proof
            else:
                assert proof["matched"], proof
                if single:
                    assert "вне плана  ·  без изменений" in proof["details"], proof
            if single:
                skipped=next(line for line in ws.engine.snapshot["lines"] if line["slot"]==other)
                assert not core.load_binding(skipped) and not core.load_baseline(skipped)
                print("PASS", mode, "companion", proof["reason"] or "unchanged", "no second receipt",flush=True)
        assert "observation" not in call("read")
        assert len(phone.sent_selectors) == sends
        if recovery_mode:
            snapshot = ws.engine.snapshot
            line = next(r for r in snapshot["lines"] if r["slot"] == "kOne")
            owner = {k:snapshot[k] for k in ("udid","hardware","product","version","build")}
            donor = next(cache.rglob("MTN_cy.bundle"))
            core.save_recovery_bundle(line, donor, "com.apple.MTN_cy", donor.parent.parent.name,
                                      metadata={} if mode=='legacyRollback' else {"device":owner})
            point=core.recovery_dir(line)/'metadata.json'
            saved_point=point.read_bytes()
            if mode.startswith('rollbackPair'):
                other=next(r for r in snapshot["lines"] if r["slot"]=="kTwo")
                core.save_recovery_bundle(other,donor,"com.apple.MTN_cy",donor.parent.parent.name,metadata={"device":owner})
                other_binding=core.load_binding(other)
                other_point=core.recovery_dir(other)/'metadata.json'
                old=other_point.read_bytes()
                offer=call("rollback",handle=ws.handle)
                assert [i['slot'] for i in offer['choices']]==['kOne','kTwo']
                save=core.save_binding
                held={}
                def inject(*args,**kwargs):
                    if kwargs.get('reason')=='reset-started' and args[0]['slot']=='kTwo':
                        if mode=='rollbackPairSpace':
                            held['full']=True
                            raise OSError('disk full')
                        if mode=='rollbackPairFile':
                            held['file']=other_point.rename(home/'held-point.json')
                    return save(*args,**kwargs)
                with patch.object(core,'save_binding',inject):
                    answer=call("apply",handle=ws.handle,ticket=offer['ticket'],slots=['kTwo','kOne'])
                info=answer.get('data') or answer
                print("PAIR-ROLLBACK",mode,len(phone.sent_selectors)-2,phone.resets,phone.restarts-1,
                      info.get('status',info.get('code')),(core.load_binding(line) or {}).get('status'),flush=True)
                assert point.read_bytes()==saved_point and held.get('file',other_point).read_bytes()==old
                if mode=='rollbackPairOK':
                    assert not held and answer['success'] and info['status']=='reported'
                    assert phone.resets==2 and len(phone.sent_selectors)==6 and phone.restarts==3
                    assert all(s.bundle=='com.apple.MTN_cy' for s in phone.sims)
                    assert call('read')['observation']['matched']
                else:
                    assert held and not ws.observation and phone.restarts==2
                    assert len(phone.sent_selectors)==3 and phone.resets==1 and phone.sent_selectors[-1]==phone.sims[0].selector
                    assert core.load_binding(line)['status']==core.BINDING_UNBOUND
                    assert core.load_binding(other)==other_binding
                    assert (not answer['success'] or info['status']=='unconfirmed') and phone.sims[1].bundle=='com.apple.MobiCom_mn'
                print("PASS",mode,flush=True)
                return
            before_check=(len(phone.sent_selectors),phone.restarts,len(decisions))
            candidate = call("rollback", handle=ws.handle)
            if mode=='legacyRollback':
                assert not candidate['choices'] and any('не указано устройство' in x for x in candidate['blockers'])
                assert point.read_bytes()==saved_point and core.load_recovery_bundle(line)
                assert before_check==(len(phone.sent_selectors),phone.restarts,len(decisions))
                assert not candidate['ticket'] and not ws.pending
                print('PASS legacyRollback readable, no RESET, no prompt or metadata change',flush=True)
                return
            assert [i["slot"] for i in candidate["choices"]] == ["kOne"], candidate
            reset = core.execute_reset
            if mode.startswith('rollbackGap'):
                saved=core.load_binding(line)
                held={}
                send_plan,save,prepare=core.execute_plan,core.save_binding,core.prepare_package
                def damage():
                    assert not held
                    p=point
                    if mode=='rollbackGapPending':
                        core.save_recovery_bundle(line,donor,"com.apple.MTN_cy",donor.parent.parent.name,
                                                  pending=True,metadata={"device":owner})
                        p=point.with_name('pending-metadata.json')
                    elif mode=='rollbackGapFile':
                        file,=packages[-1].glob('*.ipcc')
                        assert file.resolve().is_relative_to(home)
                        p=file.rename(home/'rollback.ipcc')
                    elif mode=='rollbackGapBaseline':
                        p=core.baseline_path(line)
                        assert p.resolve().is_relative_to(home)
                        p=p.rename(home/'baseline-removed.json')
                    else:
                        core.write_receipt(p,dict(core.read_private_receipt(p),origin='other generation'))
                    held[p]=p.read_bytes()
                packages=[]
                def prepared(*args,**kwargs):
                    folder=prepare(*args,**kwargs)
                    packages.append(folder)
                    return folder
                async def before_reset(entries):
                    if mode not in ('rollbackGapLate','rollbackGapResume'):damage()
                    return await reset(entries)
                def updated(*args,**kwargs):
                    result=save(*args,**kwargs)
                    if mode=='rollbackGapLate' and kwargs.get('reason')=='reset-started':
                        damage()
                    return result
                async def resume(*args,**kwargs):
                    if mode=='rollbackGapResume':damage()
                    return await send_plan(*args,**kwargs)
                with patch.multiple(core,execute_reset=before_reset,save_binding=updated,prepare_package=prepared,execute_plan=resume):
                    answer=call("apply",handle=ws.handle,ticket=candidate['ticket'],slots=['kOne'])
                info=answer.get('data') or answer
                print("GAP",mode,len(phone.sent_selectors)-2,phone.restarts-1,info.get('code',info.get('status')),flush=True)
                assert held and all(p.read_bytes()==b for p,b in held.items())
                assert not ws.observation and (not answer['success'] or info['status']=='unconfirmed')
                if mode=='rollbackGapResume':
                    assert len(phone.sent_selectors)==3 and phone.restarts==2 and phone.resets==1
                    assert core.load_binding(line)['status']==core.BINDING_UNBOUND
                else:
                    assert len(phone.sent_selectors)==2 and phone.restarts==1 and not phone.resets
                    assert core.load_binding(line)==saved and 'SIM 1' in info['message']
                print('PASS',mode,flush=True)
                return
            stage_checked=[]
            async def between(steps):
                result = await reset(steps)
                assert result is core.WriteResult.RESET_REPORTED
                if mode == 'betweenProfile':
                    phone.sims[0].version = '74.9'
                elif mode == 'betweenAttempt':
                    core.save_binding(line, core.BINDING_UNBOUND, reason="reset-confirmed", device=owner)
                elif mode == 'betweenGeneration':
                    path = core.recovery_dir(line) / "metadata.json"
                    changed = core.read_private_receipt(path)
                    changed["origin"] = "previous-attempt"
                    core.write_receipt(path, changed)
                stage_checked.append(mode)
                return result
            with patch.object(core,"execute_reset",between):
                answer = call("apply", handle=ws.handle, ticket=candidate['ticket'], slots=['kOne'])
            assert stage_checked==[mode], 'No successful reset and second-stage challenge'
            if mode.startswith('between'):
                assert len(phone.sent_selectors)==3 and phone.restarts==2
                assert core.load_recovery_bundle(line)
                print("PASS", mode, "second stage stopped, backup intact", flush=True)
                return
            assert answer["status"] == "reported" and len(phone.sent_selectors)==4 and phone.restarts==3
            assert phone.sims[0].bundle=='com.apple.MTN_cy' and phone.sims[1].bundle=='com.apple.MobiCom_mn'
            assert call("read")["observation"]["matched"]
        if mode in ('resetTrustLog','resetTrustRead'):
            import asyncio
            from pymobiledevice3.exceptions import UserDeniedPairingError
            from unittest.mock import AsyncMock
            first,sibling=ws.engine.snapshot['lines']
            original=core.watch_reset_answer
            send=core._dispatch
            read=core._read_states_waiting
            waiting=asyncio.Event()
            sent=asyncio.Event()
            def refuse():
                assert core.reconnect.trust_declined(UserDeniedPairingError('test'))
            async def monitor(serial,selector,ready,answered,data):
                if waiting.is_set():
                    return await original(serial,selector,ready,answered,data)
                ready.set()
                waiting.set()
                if mode=='resetTrustRead':
                    await asyncio.Event().wait()
                await sent.wait()
                refuse()
                answered.set()
            async def dispatch(*args):
                await send(*args)
                sent.set()
            async def reread(*args):
                result=await read(*args)
                if waiting.is_set() and mode=='resetTrustRead':
                    refuse()
                return result
            between=AsyncMock(wraps=core.wait_for_selected_lines_by_digest)
            with patch.multiple(core,watch_reset_answer=monitor,_dispatch=dispatch,
                                _read_states_waiting=reread,wait_for_selected_lines_by_digest=between):
                answer=call("reset",handle=ws.handle,slots=["kOne","kTwo"])
            assert answer["trustDenied"] and answer["status"]=="unconfirmed"
            assert between.await_count==0,'USB reopened after refusal'
            assert len(phone.sent_selectors)==(3 if mode=='resetTrustLog' else 2) and phone.restarts==1
            assert core.load_binding(sibling)['status']==core.BINDING_BOUND
            expected=core.BINDING_PENDING if mode=='resetTrustLog' else core.BINDING_BOUND
            assert core.load_binding(first)['status']==expected
            assert not ws.handle and not ws.observation
            print('PASS',mode,'refusal final, no more USB, previous state preserved',flush=True)
            return
        if mode in ("resetHaltAccept", "resetHaltMissing", "resetHaltDisconnect", "resetHaltReject"):
            first,sibling=ws.engine.snapshot['lines']
            first_key=phone.sims[0].selector
            intact=core.binding_path(sibling).read_bytes()
            old_send, old_note = core._dispatch, core._note_reset_message
            if mode == "resetHaltAccept":
                phone.reset_answer="accept"
            async def simulated_send(*args):
                if mode == "resetHaltReject":
                    core.reconnect.mark_transfer()
                    raise core.InstallRejectedError("explicit refusal")
                await old_send(*args)
                if mode == "resetHaltDisconnect":
                    raise core.InstallResultUnknownError("lost response")
            def simulated_note(message, selector, evidence, **kwargs):
                if mode=="resetHaltMissing" and "Deleting Bundle" in message:
                    return
                old_note(message, selector, evidence, **kwargs)
            from unittest.mock import AsyncMock
            between=AsyncMock(wraps=core.wait_for_selected_lines_by_digest)
            with patch.multiple(core,_dispatch=simulated_send,_note_reset_message=simulated_note,
                                wait_for_selected_lines_by_digest=between):
                answer=call("reset",handle=ws.handle,slots=["kOne","kTwo"])
            refused=mode=="resetHaltReject"
            assert phone.sent_selectors[2:]==([] if refused else [first_key]),"transfer continued on a second SIM"
            assert phone.restarts==(1 if refused else 2) and between.await_count==0
            assert core.binding_path(sibling).read_bytes()==intact
            assert answer["status"]==("failed" if refused else "unconfirmed"),answer.get("status")
            assert not ws.observation and not ws.handle
            if refused:
                assert "SIM 1" in answer["message"]
            expected=core.BINDING_BOUND if refused else (
                core.BINDING_UNBOUND if mode=="resetHaltDisconnect" else core.BINDING_PENDING)
            assert core.load_binding(first)["status"]==expected
            assert call("read")["handle"] and len(phone.sent_selectors)==(2 if refused else 3)
            print('PASS',mode,'second SIM untouched, only the sent request observed',flush=True)
            return
        if mode in ("resetTraceStopped", "resetTraceConflict"):
            first,sibling=ws.engine.snapshot['lines']
            original_note = core._note_reset_message
            visited = []
            def note(message, selector, evidence, **kwargs):
                original_note(message, selector, evidence, **kwargs)
                if "Deleting Bundle" in message and evidence.get("removed"):
                    visited.append(True)
                    if mode == "resetTraceStopped":
                        raise OSError("simulated trace ended")
                    original_note("Verification is failing " + selector, selector, evidence, **kwargs)
            with patch.object(core,"_note_reset_message",note):
                answer=call("reset",handle=ws.handle,slots=["kOne"])
            assert visited==[True]
            assert answer["status"]=="unconfirmed" and not ws.observation and not ws.handle,answer
            assert core.load_binding(first)["status"]==core.BINDING_PENDING
            assert core.load_binding(sibling)["status"]==core.BINDING_BOUND
            assert "Прочитать по USB" in answer["message"]
            fresh=call("read")
            assert fresh["handle"] and not fresh.get("observation")
            assert phone.sent_selectors[2:]==[phone.sims[0].selector] and phone.restarts==2
            print('PASS',mode,'trace inconclusive, pending state, no automatic retry',flush=True)
            return
        if mode in ("resetOld","resetGeneric"):
            first,sibling=ws.engine.snapshot['lines']
            if mode=='resetOld':
                phone.sims[0].system=('com.apple.Tele2_ru','60.0')
            else:
                phone.reset_answer='accept'
            answer=call("reset",handle=ws.handle,slots=["kOne"])
            assert answer['status']=='unconfirmed' and not ws.observation and not ws.handle,answer
            assert 'Прочитать по USB' in answer['message'] and 'не отправляйте' in answer['message']
            assert 'журнал' in answer['message'] and 'привязка не снялась' not in answer['message'].lower()
            assert phone.sent_selectors[2:]==[phone.sims[0].selector] and phone.restarts==2
            assert core.load_binding(first)['status']==core.BINDING_PENDING
            assert core.load_binding(sibling)['status']==core.BINDING_BOUND
            lines=[json.loads(line).get('message','') for log in (home/'logs').glob('*.log')
                   for line in log.read_text('utf-8-sig').splitlines() if line.strip()]
            begin='по каталогу ожидается' if mode=='resetOld' else 'привязка может остаться'
            start=next(i for i,s in enumerate(lines) if begin in s)
            end=' '.join(lines[start:])
            assert 'безопасен' not in end and 'старым способом' not in end,'unsafe retry hint'
            assert 'не повторяйте сброс' in end.lower() and 'по USB' in end,'missing manual check hint'
            fresh=call("read")
            assert fresh['handle'] and 'observation' not in fresh
            assert len(phone.sent_selectors)==3 and phone.restarts==2
            print('PASS',mode,'uncertain reset, consistent journal, separate read, no retry',flush=True)
            return
        reset_fault=mode.removesuffix('Second')
        if reset_fault in ("resetDrift","resetEvidence","resetLostAck","resetCorrupt"):
            first,sibling=ws.engine.snapshot['lines']
            if mode.endswith('Second'):
                first,sibling=sibling,first
            expected_line="SIM 1" if first["slot"]=="kOne" else "SIM 2"
            pending=core.binding_path(first)
            observed=core.evidence_path(first)
            previous=core._observe_restart
            held={}
            async def changed(*args,**kwargs):
                result=await previous(*args,**kwargs)
                assert kwargs.get('reset')
                original=core.read_private_receipt(pending)
                assert original['reason']=='reset-started'
                if reset_fault=='resetDrift':
                    core.write_receipt(pending,dict(original,attempt='another-operation'))
                elif reset_fault=='resetEvidence':
                    core.write_receipt(observed,dict(format=1,selector_sha256=core.selector_digest(first),
                        attempt='unrelated',phase=core.VERIFIED_PHASE,observed=core._identity(first)))
                elif reset_fault=='resetCorrupt':
                    pending.write_bytes(b'{')
                for file in (pending,observed):
                    held[file]=file.read_bytes() if file.exists() else None
                return result
            original_write=core._write_binding_record
            def partial_write(state,record):
                if reset_fault=='resetLostAck' and record['status']==core.BINDING_UNBOUND and core.binding_path(state)==pending:
                    return True
                return original_write(state,record)
            with patch.object(core,"_observe_restart",changed),patch.object(core,"_write_binding_record",partial_write):
                answer=call("reset",handle=ws.handle,slots=["kOne","kTwo"])
            assert len(held)==2 and len(phone.sent_selectors)==4 and phone.restarts==2
            for file,prior in held.items():
                assert (file.read_bytes() if file.exists() else None)==prior,'reset overwrote another operation'
            assert core.load_binding(sibling)['status']==core.BINDING_UNBOUND
            assert answer['status']=='unconfirmed' and not ws.observation,answer
            assert answer.get("localIssue") and expected_line in answer['message'] and "Data" in answer['message'], 'missing PC warning'
            assert "разблокируйте" not in answer['message'] and phone.udid not in answer['message']
            # A user can read again. It must not synthesize a receipt, reissue
            # either write or turn the former operation into a reported success.
            count=len(decisions)
            second_read=call("read")
            assert not second_read.get('observation') and second_read['handle']
            assert len(decisions)==count and len(phone.sent_selectors)==4 and phone.restarts==2
            for file,prior in held.items():
                assert (file.read_bytes() if file.exists() else None)==prior,'read rewrote an unresolved result'
            assert core.load_binding(sibling)['status']==core.BINDING_UNBOUND
            print('PASS',mode,'reset conflict contained, sibling recorded, no retry',flush=True)
            return
        if mode == "reset":
            notices.clear()
            answer = call("reset", handle=ws.handle, slots=["kOne","kTwo"])
            fresh = call("read")
            assert len(phone.sent_selectors) == 4 and phone.restarts == 2
            assert answer["status"] == "reported" and fresh["observation"]["matched"], answer
            assert [row["profile"] for row in fresh["lines"].values()] == ["Tele2_ru", "MegaFon_ru"]
        print(f"PASS {mode}: {answer['status']}, sends={len(phone.sent_selectors)}, "
              f"restarts={phone.restarts}, phases={','.join(notices)}", flush=True)


def exercise_pair(mode, home, phone, pair, line):
    """Run the fork's alternate module entry with verified input and a fake USB link."""
    import asyncio
    import hashlib
    from types import SimpleNamespace
    from tools import install_prepared_pair as driver
    handoff=home/'staging'
    handoff.mkdir()
    args=SimpleNamespace(command='switch',direction='forward',verify_timeout=1.5,slot=line['slot'],
                         execute=mode!='pairActive',pair=pair,state_dir=handoff)
    manifest=driver.load_manifest(pair)
    key=hashlib.sha256(json.dumps(dict(selector=manifest['selector_sha256'],target=manifest.get('target'),
        packages=[{k:entry.get(k) for k in ('role','bundle_identifier','bundle_version','sha256')}
                  for entry in manifest['packages']]),sort_keys=True).encode()).hexdigest()[:16]
    marker=handoff/f'.{key}-forward-switch-sent.once'
    content=b'other observation'
    receipt=handoff/f'{key}-forward-switch-result.json'
    if mode=='pairHistory':
        receipt.write_bytes(content)
    held={}
    if mode=='pairActive':
        entry=driver.package_entry_for(manifest,'forward')
        phone.sims[0].bundle=entry['bundle_identifier']
        phone.sims[0].version=entry['bundle_version']
        marker.write_bytes(content)
    reads=[]
    read=driver.read_state
    async def current(slot):
        state=await read(slot)
        reads.append(1)
        if mode=='pairRace' and len(reads)==2:
            marker.write_bytes(content)
        if mode=='pairBefore' and len(reads)==2:
            return dict(state,bundle_version='99.0')
        return state
    send=driver.send_once
    async def invoke(*args,**kwargs):
        if mode=='pairReject':
            marker.write_bytes(content)
            raise driver.InstallRejectedError('rejected')
        return await send(*args,**kwargs)
    restart=driver.restart_once
    observe=driver.wait_for_verified_state
    save=core.record_verified_evidence
    def drift():
        path=core.binding_path(line)
        if mode=='pairProof':
            path=core.evidence_path(line)
            core.write_receipt(path,dict(format=1,selector_sha256=core.selector_digest(line),
                attempt='different',phase=core.VERIFIED_PHASE,observed=core._identity(line)))
        else:
            core.write_receipt(path,dict(core.load_binding(line),attempt='different'))
        held[path]=path.read_bytes()
    async def verify(*args,**kwargs):
        state=await observe(*args,**kwargs)
        if mode in ('pairAttempt','pairProof'):drift()
        return state
    def stage(*args,**kwargs):
        result=save(*args,**kwargs)
        if mode=='pairAfterCheck':drift()
        return result
    async def restart_pair(**kwargs):
        if mode=='pairSilent':
            phone.restart_mode='silent'
        try:
            await restart(**kwargs)
        except driver.RestartResultUnknownError:
            if mode not in ('pairAlias','pairHigher','pairBuild','pairSlot'):
                raise
        if mode=='pairAlias':
            phone.sims[0].version+='.0'
        if mode=='pairHigher':
            phone.sims[0].version='88.0'
        if mode=='pairBuild':
            phone.build='24D444'
        if mode=='pairSlot':
            phone.sims[0].mnc='99'
    with patch.multiple(driver,read_state=current,send_once=invoke,restart_once=restart_pair,
                        wait_for_verified_state=verify),patch.object(core,'record_verified_evidence',stage):
        try:
            code=asyncio.run(driver._run(args))
        except (driver.BuildError,FileExistsError):
            if mode not in ('pairReject','pairRace','pairBefore'):raise
            code=-1
    if mode in ('pairRace','pairActive','pairReject'):
        assert marker.exists() and marker.read_bytes()==content,'other marker lost'
        assert not phone.sent_selectors and not phone.restarts and not core.load_binding(line)
    elif mode=='pairBefore':
        assert code==-1 and not phone.sent_selectors and not marker.exists() and not core.load_binding(line)
    elif mode in ('pairAlias','pairHigher','pairBuild','pairSlot','pairSilent'):
        assert code==3 and marker.exists() and len(phone.sent_selectors)==1,'mismatched result trusted'
        assert core.load_binding(line)['status']==core.BINDING_PENDING
    elif mode in ('pairAttempt','pairProof','pairAfterCheck'):
        assert held and all(path.exists() and path.read_bytes()==value for path,value in held.items()),'another attempt replaced'
        assert code==3 and marker.exists() and len(phone.sent_selectors)==phone.restarts==1
    else:
        if mode=='pairHistory':
            assert receipt.read_bytes()==content,'earlier report overwritten'
            assert len(list(handoff.glob('*switch-result.json')))==2
        assert mode in ('pairOK','pairHistory') and code==0 and len(phone.sent_selectors)==phone.restarts==1
        assert not marker.exists() and core.load_binding(line)['status']==core.BINDING_BOUND
        assert core.load_binding(line)['device_proof']==core.device_proof(line)
    print('PASS',mode,'standalone simulated transport, sends',len(phone.sent_selectors),flush=True)


def privacy_check(home, probe, capture, mode):
    # No raw test identifiers leak into responses, progress, names, operation
    # receipts or logs. Private prepared packages necessarily contain the SIM
    # selector in their internal member names. These are never diagnostics.
    found=[]
    counts=dict(files=0,local=0,frames=len(capture))
    for frame in capture:
        if any(value in frame for value in probe):found.append("ipc")
    for path in home.rglob("*"):
        assert not path.is_symlink() and not path.is_junction()
        if any(value in path.name for value in probe):found.append("name")
        if not path.is_file() or path.relative_to(home).parts[0] in ('cdn','Profiles'):continue
        counts['files']+=1
        raw=path.read_bytes()
        if path.suffix=='.ipcc':
            assert not any(value.encode() in raw for value in probe[:2])
            with ZipFile(path) as payload:
                if any(value in key for key in payload.namelist() for value in probe[2:]):
                    counts['local']+=1
            continue
        if any(value.encode() in raw for value in probe):found.append(path.suffix)
    print('PRIVACY',mode,json.dumps(counts),flush=True)
    assert counts['frames'] and counts['files'] and not found,sorted(set(found))


DEFAULT_MODES = tuple("""
    normal delayed stop timeout silent reset resetTraceStopped resetTraceConflict
    resetHaltAccept resetHaltMissing resetHaltDisconnect resetHaltReject
    higher partial alias split first second sibling otherVersion beforeSibling
    beforeVersion beforeRemoval beforeCard beforeSkipped stalePlan wrongDialog
    rollback betweenProfile betweenAttempt betweenGeneration trustSecond cachedRestore
    prepareContext catalogBoards
""".split())

UPDATE_MODES = tuple("""
    updateBoth updateChanged updateAttempt updateOwner updateDecline updateDeclineHeld
    updateRetryDrift updateRetryProof updateRetryMissing updateRetryAccept
    updatePointRemoved updatePointShift updatePointPackage updatePointLate updatePointRetry updatePointSecond updatePointBaseline
    updateHistoryConsent updateHistoryPrepared updateHistoryAppeared updateHistorySent updateHistoryOK
    updateRoundBoth updateRoundFirst updateRoundSecond updateRoundResume
""".split())

MODES = DEFAULT_MODES + UPDATE_MODES + tuple("""versionGap receiptFinal receiptTransient receiptInterrupted
    resetTrustLog resetTrustRead resetOld resetGeneric resetNoRecord resetSameId legacyRollback
    rollbackGapRecord rollbackGapFile rollbackGapBaseline rollbackGapPending rollbackGapLate rollbackGapResume
    rollbackPairOK rollbackPairSpace rollbackPairFile
    afterAttempt afterProof afterMissing afterEvidence afterCheck
    returnGuardMix returnGuardLost returnGuardFile returnGuardLater returnGuardSecond
    returnGuardRetry returnGuardClean
    pairOK pairHistory pairRace pairActive pairReject pairAttempt pairAfterCheck pairProof
    pairSilent pairBefore pairAlias pairHigher pairBuild pairSlot
    wireComplete wireDenied wireEmpty wireLost wireMasked wireReject wireRestartDenied
""".split()) + tuple(
    name+suffix for name in ("resetDrift","resetEvidence","resetLostAck","resetCorrupt")
    for suffix in ("","Second"))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--original", type=Path, required=True)
    parser.add_argument("--cache", type=Path, required=True)
    parser.add_argument("--previous", type=Path,help="Previous iOS cache of the same model for update scenarios")
    parser.add_argument("--check-private",action="store_true")
    parser.add_argument("--prompt-samples",type=Path,help="New NDJSON fixture for the WPF confirmwire lab")
    parser.add_argument("--profiles", type=Path, default=ROOT/"artifacts/portable/profiles.zip")
    parser.add_argument("--modes", nargs="+", choices=MODES, default=DEFAULT_MODES)
    systems = {
        # Synthetic device, board, OS, initial carrier version and target version.
        "24B156": ("iPhone18,1", "V53AP", "27.2.1", "73.0", "73.0"),
        "24C69": ("iPhone18,1", "V53AP", "27.3", "74.0", "74.0"),
        "24D5036h": ("iPhone17,2", "D94AP", "27.4", "74.5", "74.5.1"),
    }
    parser.add_argument("--build", choices=systems, default="24B156")
    args = parser.parse_args()
    if len(set(args.modes)) != len(args.modes):
        parser.error("Choose each scenario once per run")
    if not args.previous and any(name in UPDATE_MODES for name in args.modes):
        parser.error("Update scenarios require --previous with a separate verifiable catalog")
    product, board, os_version, native, target_version = systems[args.build]
    print("Virtual", product, board, os_version, args.build, flush=True)
    assert __debug__ and Path(core.__file__).resolve().is_relative_to(ROOT / "engine/lib")
    sys.path.append(str(args.original.resolve()))
    from legacy_fixtures.fake_phone import FakePhone, Sim
    prompts=[]
    for mode in args.modes:
        sims = [Sim("kOne", "250200000000001", "8970200000000000011", "250", "20", "com.apple.Tele2_ru", native),
                Sim("kTwo", "250020000000002", "8970020000000000022", "250", "02", "com.apple.MegaFon_ru", native)]
        phone = FakePhone(sims, product=product, hardware=board, ios=os_version, build=args.build)
        with tempfile.TemporaryDirectory(prefix="Prism-qa-") as tmp:
            home=Path(tmp).resolve()
            probe=[phone.udid,home.name]+[v for sim in sims for v in (sim.imsi,sim.iccid)]
            capture=[] if args.check_private or args.prompt_samples else None
            exercise(home, args.cache, args.profiles, phone, mode, target_version, args.previous, capture)
            if capture is not None:
                privacy_check(home,probe,capture,mode)
                if args.prompt_samples:
                    prompts.extend(obj for raw in capture if (obj:=json.loads(raw)).get("type")=="confirm")
    if args.prompt_samples:
        assert prompts
        with args.prompt_samples.open("x",encoding="utf-8",newline="\n") as dest:
            for event in prompts:
                dest.write(json.dumps(event,ensure_ascii=False)+"\n")
        print("Prompts",len(prompts),sorted({x["kindName"] for x in prompts}))


if __name__ == "__main__":
    main()
