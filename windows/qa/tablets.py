"""Offline checks for Cellular tablets. No USB, HTTP, pairing or on-device writes."""
import asyncio
import contextlib
import io
import json
import os
from pathlib import Path
import plistlib
import sys
import types
import unittest
from unittest.mock import AsyncMock, Mock, patch
from zipfile import ZipFile

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ['USBMUXD_SOCKET_ADDRESS']='127.0.0.1:0'
os.environ['CARRIER_CDN_OFFLINE']='1'

import carrier_app as core
from carrier_cdn.tablets import TABLETS,supported_product
from carrier_cdn.discovery import valid_ipsw_url
from carrier_cdn.ota import confirm_target
from carrier_cdn.ipsw import select_image
from carrier_cdn.errors import DynamicError
from gui_backend import Engine,identity
from tools import read_phone_carrier_state as probe
from tools.build_selector_ipcc import signature_group,BuildError

DEVICE=dict(product='iPad17,2', hardware='J818AP',build='24C69',version='27.3')
ORIGINAL=dict(bundle_identifier='com.apple.MegaFon_ru',bundle_version='74.0')
LINE=dict(**DEVICE,**ORIGINAL,slot='kOne',mcc='250',mnc='02')
def sample(name='MobiCom_mn'):
    return dict(identifier='com.apple.'+name,version='74.0',compatibility_score=400,
                key='catalog-'+name,path='virtual/'+name+'.bundle',label=name,
                cdn=dict(device='iPad17,2',hardware='j818',build='24C69',index_ios='27.3'))

class TabletSupport(unittest.TestCase):
    def test_device_list_in_download_screen_matches_final_file_check(self):
        from carrier_cdn import index
        meta={'files':['carrier.plist','supported_devices.plist'],'override_groups':[]}
        for contents,expected in [
                ({'SupportedDevices':['J818AP']},300),
                ({'SupportedDevicesExactMatch':'J821AP','SupportedDevices':['J818AP']},150),
                ({'SupportedDevicesExactMatch':['J821AP'],
                  'SupportedSIMOverrides':{'private':{'SupportedDevices':['J818AP']}}},150),
                ({'SupportedDevices':['iPad17,2']},300),
                ({'SupportedDevices':['invalid']},50)]:
            with self.subTest(case=contents):
                raw={'carrier.plist':b'DATA','supported_devices.plist':plistlib.dumps(contents)}
                index.record_device_scope(meta,raw)
                self.assertNotIn('private',str(meta))
                score,_=index.compatibility(meta,DEVICE)
                self.assertEqual(score,expected)
                self.assertEqual(index.supported_score(score,tablet=True),
                                 index.tablet_files_match(raw,DEVICE))
        index.record_device_scope(meta,{'carrier.plist':b'DATA'})
        self.assertEqual(index.compatibility(meta,DEVICE)[0],index.OTHER_BOARD)
        self.assertTrue(meta['device_scope_error'])
        meta['files']=['carrier.plist']
        index.record_device_scope(meta,{'carrier.plist':b'DATA'})
        self.assertEqual(index.compatibility(meta,DEVICE)[0],300)
        self.assertNotIn('device_scope_error',meta)

    def test_planner_rejects_malformed_or_conflicting_tablet_evidence(self):
        row=sample()
        for change in (dict(compatibility_score='400'),dict(compatibility_score=400.0),
                       dict(compatibility_score=450),dict(compatibility_score=None),
                       dict(cdn=dict(row['cdn'],version='75.1')),
                       dict(cdn=dict(row['cdn'],hardware=['J818AP']))):
            with self.subTest(case=change),self.assertRaises(core.BuildError):
                core.require_profile_installable(row|change,LINE)

    def test_tablet_blocks_advisory_miss_in_files_even_if_directory_said_exact(self):
        import tempfile
        with tempfile.TemporaryDirectory() as h,patch.object(core,'bundle_path',return_value=Path(h)):
            path=Path(h)
            core.require_suitable(sample(),LINE)
            (path/'supported_devices.plist').write_bytes(
                plistlib.dumps(dict(SupportedDevicesExactMatch=['J821AP'])))
            with self.assertRaises(core.BuildError):
                core.require_suitable(sample(),LINE)
            with self.assertRaises(core.BuildError):
                core.require_suitable(dict(sample(),path=''),LINE)
            (path/'overrides_J818_J820.plist').write_bytes(plistlib.dumps({}))
            core.require_suitable(sample(),LINE)

    def test_signed_tablet_material_is_checked_for_the_real_board(self):
        from carrier_cdn.index import tablet_files_match
        self.assertTrue(tablet_files_match({'carrier.plist':b'DATA'},DEVICE))
        allow=plistlib.dumps({'SupportedDevices':['iPad17,2']})
        deny=plistlib.dumps({'SupportedDevicesExactMatch':['J821AP']})
        valid={'supported_devices.plist':allow,'carrier.plist':b'DATA'}
        self.assertTrue(tablet_files_match(valid,DEVICE))
        self.assertFalse(tablet_files_match(valid,dict(DEVICE,hardware='J821AP')))
        self.assertFalse(tablet_files_match(valid,dict(DEVICE,product='iPhone18,1')))
        self.assertFalse(tablet_files_match({},DEVICE))
        for raw in (deny,b'bad',plistlib.dumps({'SupportedDevices':True})):
            self.assertFalse(tablet_files_match(valid|{'supported_devices.plist':raw},DEVICE))
        self.assertFalse(tablet_files_match(valid|{'overrides_J821.plist':b'OTHER'},DEVICE))
        self.assertTrue(tablet_files_match(valid|{'overrides_J818AP_J821.plist':b'EXACT'},DEVICE))

    def test_single_download_respects_same_device_as_the_catalog(self):
        import cs_packages as packs
        engine=Mock()
        engine.cache_status.return_value='Проверен'
        row=sample()
        row['cdn']['bundle']='MobiCom_mn.bundle'
        with patch.object(packs,'settings',return_value=((),None,None)):
            self.assertTrue(packs.single_status(engine,DEVICE,row)['eligible'])
            for change in (dict(compatibility_score=150),dict(compatibility_score=50),
                           dict(compatibility_score=0),dict(cdn=None),
                           *(dict(cdn=dict(row['cdn'],**{k:'changed'}))
                             for k in ('device','hardware','index_ios','build'))):
                with self.subTest(case=change):
                    result=packs.single_status(engine,DEVICE,dict(row,**change))
                    self.assertFalse(result['eligible'])
                    self.assertEqual(result['state'],'saved')

    def test_incomplete_or_wrong_board_never_becomes_eligible_after_removal(self):
        import cs_packages as packs
        row=sample()
        for score in (0,50,100,150,None,'bad'):
            with self.subTest(score=score):
                data=packs.missing_status(DEVICE,dict(row,compatibility_score=score))
                self.assertEqual(data['state'],'cloud')
                self.assertFalse(data['eligible'])
        self.assertTrue(packs.missing_status(DEVICE,row)['eligible'])
        self.assertTrue(packs.missing_status(dict(product='iPhone18,1'),
                         dict(row,compatibility_score=150,cdn=None))['eligible'])

    def test_inventory(self):
        rows=json.loads((ROOT/'app/Assets/Builds.json').read_bytes())
        self.assertEqual({p for p in rows if p.startswith('iPad')},set(TABLETS))
        self.assertEqual(len(TABLETS),34)
        self.assertEqual(len({v[0].lower() for v in TABLETS.values()}),34)
        self.assertTrue(all(len(rows[d])>1 for d in rows))
        for device,(board,*_) in TABLETS.items():
            current=rows[device][0]
            core.require_model(dict(product=device,hardware=board,version=current['version']))
            self.assertTrue(supported_product(device))
        self.assertFalse(any(map(supported_product,('iPad17,1','iPad13,5','iPad8,1','iPad7,11','iPad99,2','AppleTV14,1',None))))
    def test_urls(self):
        def url(prefix):
            return 'https://updates.cdn-apple.com/2026FallFCS/test/'+prefix+'_27.3_24C69_Restore.ipsw'
        shared=url('iPad17,1,iPad17,2,iPad17,3,iPad17,4')
        self.assertTrue(valid_ipsw_url(shared,'iPad17,2','24C69'))
        self.assertTrue(valid_ipsw_url(url('iPad_Pro_Spring_2021'),'iPad13,6','24C69'))
        self.assertFalse(valid_ipsw_url(url('iPad_Pro_Spring_2021'),'iPad13,2','24C69'))
        self.assertFalse(valid_ipsw_url(shared,'iPad17,1','24C69'))
        self.assertFalse(valid_ipsw_url(shared,'iPad17,2','24C65'))
        self.assertFalse(valid_ipsw_url(shared,'iPhone18,1','24C69'))
        self.assertFalse(valid_ipsw_url(url('iPhone18,1'),'iPad17,2','24C69'))
    def test_device_and_manifest_checks(self):
        for bad in (dict(product='iPad17,1'),dict(hardware='J821AP'),dict(version='17.7.2'),dict(version='')):
            with self.assertRaises(core.BuildError):core.require_model(DEVICE|bad)
        with self.assertRaisesRegex(DynamicError,'board'):
            select_image(dict(ProductBuildVersion='24C69',SupportedProductTypes=['iPad17,2','iPad17,4']),
                         'iPad17,2','J821AP','24C69')
        self.assertIsNone(core.matching_family({'families':[dict(products=['iPad17,2'],hardwares=['J818AP'])]},DEVICE))
        self.assertEqual(core.recommended_rows([sample()],LINE),[])
    def test_sources(self):
        core.require_profile_installable(sample(),LINE)
        for data in (dict(device='iPhone18,1'),dict(hardware='J821AP'),dict(build='24C65'),dict(index_ios='27.2.1')):
            item=sample()
            item['cdn'].update(data)
            with self.assertRaises(core.BuildError):core.require_profile_installable(item,LINE)
        for bad in (dict(cdn=None),dict(compatibility_score=100)):
            with self.assertRaises(core.BuildError):core.require_profile_installable(sample()|bad,LINE)
    def test_signed_members(self):
        for key in ('A002_certificate.crt','carrier_ota.pri'):
            self.assertEqual(signature_group(key),'common')
            with self.assertRaises(BuildError):signature_group('other/'+key)
        with self.assertRaises(BuildError):signature_group('carrier_other.pri')
    def test_update_inventory(self):
        product='iPad13,6'
        models=['iPad13,4',product,'iPad13,7']
        boards=['J517AP','J518AP','J518xAP']
        def check(**alter):
            item=dict(Build='22H124',ProductVersion='18.7.2',ProductType='iPad13,4',DeviceClass='iPad',HardwareModel='J518xAP')
            top=dict(Build='22H124',OSVersion='18.7.2',SupportedDeviceModels=boards,SupportedDevices=models)
            ids=[dict(Info=dict(Variant='Customer Software Update',RestoreBehavior='Update',DeviceClass=d)) for d in boards]
            meta=dict(ProductBuildVersion='22H124',ProductVersion='18.7.2',SupportedProductTypes=models,BuildIdentities=ids)
            stream=io.BytesIO()
            with ZipFile(stream,'w') as archive:
                archive.writestr('Info.plist',plistlib.dumps({'MobileAssetProperties':top|alter.get('top',{})}))
                archive.writestr('AssetData/Info.plist',plistlib.dumps(item|alter.get('item',{})))
                archive.writestr('AssetData/boot/BuildManifest.plist',plistlib.dumps(meta|alter.get('meta',{})))
            with ZipFile(stream) as z:confirm_target(z,product,alter.get('board','J518AP'),'22H124','18.7.2')
        check()
        for bad in (dict(top={'SupportedDevices':models[:2]}),dict(meta={'SupportedProductTypes':['iPad13,4']}),
                    dict(item={'DeviceClass':'iPhone'}),dict(item={'PrerequisiteBuild':'22H20'}),
                    dict(top={'SupportedDeviceModels':boards[:2]+['J518AP']}), dict(item={'HardwareModel':'J123AP'}),
                    dict(board='J518xAP'),dict(meta={'BuildIdentities':[]}),dict(item={'Build':'22H20'})):
            with self.assertRaises(DynamicError):check(**bad)
    def test_single_line_response(self):
        values=dict(ProductType=DEVICE['product'],HardwareModel=DEVICE['hardware'],ProductVersion='27.3',BuildVersion='24C69')
        row=dict(CFBundleIdentifier=ORIGINAL['bundle_identifier'],CFBundleVersion='74.0',MCC='250',MNC='02',IsEmbedded=True)
        async def values_for(key=None):return values if not key else [row] if key=='CarrierBundleInfoArray' else ''
        device=types.SimpleNamespace(get_value=values_for,close=AsyncMock())
        usb=types.SimpleNamespace(serial='test-only',connection_type='USB')
        with patch('pymobiledevice3.usbmux.list_devices',new=AsyncMock(return_value=[usb])), \
             patch('pymobiledevice3.lockdown.create_using_usbmux',new=AsyncMock(return_value=device)):
            overview=asyncio.run(probe.read_states())
        line,=overview['lines']
        self.assertEqual(line['slot'],'kOne')
        self.assertEqual(line['bundle_identifier'],ORIGINAL['bundle_identifier'])
        self.assertFalse(core.valid_line(line))
        device.close.assert_awaited_once()
    def test_only_one_line(self):
        with patch.object(core,'_cdn_integration',return_value=None):
            for lines in ([],[LINE,LINE]):
                with self.assertRaises(core.BuildError):core.require_supported_ios(DEVICE|dict(lines=lines))
            core.require_supported_ios(DEVICE|dict(lines=[LINE]))
    def test_bind_preflight(self):
        # Exercise only the checks preceding plan construction. No package is created.
        with contextlib.ExitStack() as stack:
            for name,value in [('load_catalog',{}),('_cdn_integration',None),('valid_line',True),
                               ('device_operation_lock',contextlib.nullcontext()),('load_baseline',None)]:
                stack.enter_context(patch.object(core,name,return_value=value))
            plan=stack.enter_context(patch.object(core,'build_plan',return_value=[]))
            stack.enter_context(patch.object(core,'print',Mock()))
            engine=Engine(core)
            engine._checked_snapshot=Mock(return_value=DEVICE|dict(lines=[LINE]))
            engine._confirm_profiles=Mock(side_effect=AssertionError('unexpected transport'))
            selected=sample()
            key=identity(selected)
            engine._profiles=Mock(return_value=[selected])
            with self.assertRaises(core.BuildError):engine.bind({'kOne':key})
            plan.assert_not_called()
            with self.assertRaises(core.BuildError):engine.restore(['kOne'])
            engine._profiles.return_value.append(sample('MegaFon_ru'))
            self.assertIs(engine.bind({'kOne':key}),core.WriteResult.UNCHANGED)
            plan.assert_called_once()
            engine._confirm_profiles.assert_not_called()
    def test_restore_refuses_unscoped_package(self):
        with patch.object(core,'load_binding',return_value=None), \
             patch.object(core,'remember_baseline',return_value=ORIGINAL), \
             patch.object(core,'cached_rollback_package',side_effect=AssertionError('unscoped cache')), \
             patch.object(core,'require_suitable') as check,patch.object(core,'already_active',return_value=True):
            with self.assertRaises(core.BuildError):core.build_restore_plan([sample()],[LINE])
            self.assertEqual(core.build_restore_plan([sample('MegaFon_ru')],[LINE]),([],[]))
            check.assert_called_once()
    def test_ipad_restore_checks_source_before_reporting_active(self):
        # The selected profile name and version already match the reported SIM.
        # Neither an exact match nor an optimistic catalog score proves scope.
        import tempfile
        good=sample('MegaFon_ru')
        with contextlib.ExitStack() as stack:
            folder=Path(stack.enter_context(tempfile.TemporaryDirectory()))
            stack.enter_context(patch.object(core,'load_binding',return_value=None))
            stack.enter_context(patch.object(core,'remember_baseline',return_value=ORIGINAL))
            stack.enter_context(patch.object(core,'cached_rollback_package',side_effect=AssertionError('phone-only cache')))
            stack.enter_context(patch.object(core,'bundle_path',return_value=folder))
            active=stack.enter_context(patch.object(core,'already_active',return_value=True))
            prepare=stack.enter_context(patch.object(core,'prepare_package',side_effect=AssertionError('wrote package')))
            save=stack.enter_context(patch.object(core,'save_rollback_package',side_effect=AssertionError('changed backup')))
            def plan(profile):
                return core.build_restore_plan([profile],[LINE])
            fields=good['cdn']
            for name,change in (
                    ('model',dict(cdn=dict(fields,device='iPad17,4'))),
                    ('board',dict(cdn=dict(fields,hardware='J821AP'))),
                    ('build',dict(cdn=dict(fields,build='24B156'))),
                    ('os',dict(cdn=dict(fields,index_ios='27.2.1'))),
                    ('version',dict(cdn=dict(fields,version='74.0.0'))),
                    ('no source',dict(cdn=None)),
                    ('no file',dict(path=''))):
                with self.subTest(case=name),self.assertRaises(core.BuildError):
                    plan(good|change)
            target=folder/'supported_devices.plist'
            target.write_bytes(plistlib.dumps(dict(SupportedDevicesExactMatch=['J821AP'])))
            with self.assertRaises(core.BuildError):
                plan(good)
            active.assert_not_called()
            target.write_bytes(plistlib.dumps(dict(SupportedDevicesExactMatch=['J818AP'])))
            self.assertEqual(plan(good),([],[]))
            active.assert_called_once_with(LINE,good,restore=True)
            prepare.assert_not_called()
            save.assert_not_called()

if __name__=='__main__':unittest.main()
