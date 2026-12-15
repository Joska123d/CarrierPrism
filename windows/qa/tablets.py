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
            self.assertEqual(engine.bind({'kOne':key}),0)
            plan.assert_called_once()
            engine._confirm_profiles.assert_not_called()
    def test_restore_refuses_unscoped_package(self):
        with patch.object(core,'remember_baseline',return_value=ORIGINAL), \
             patch.object(core,'cached_rollback_package',side_effect=AssertionError('unscoped cache')), \
             patch.object(core,'require_suitable') as check,patch.object(core,'already_active',return_value=True):
            with self.assertRaises(core.BuildError):core.build_restore_plan([sample()],[LINE])
            self.assertEqual(core.build_restore_plan([sample('MegaFon_ru')],[LINE]),([],[]))
            check.assert_called_once()
if __name__=='__main__':unittest.main()
