"""OTA is an alternative input format, never a shortcut to package verification."""
import io
import plistlib
import sys
import unittest
from pathlib import Path
from unittest.mock import patch
from zipfile import ZipFile

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/"engine"),str(ROOT/"engine/lib")]
import cs_releases
from carrier_cdn.discovery import Discovery,valid_ota_url,supported_ota_release
from carrier_cdn.ota import confirm_target
from carrier_cdn.ota_archive import _bytes,collect,MiB
from carrier_cdn.errors import DynamicError
from carrier_cdn import ota_archive as archive

A,B='iPhone13,2','iPhone13,3'
URL=('https://updates.cdn-apple.com/2025SummerSeed/patches/123-12345/'
     '12345678-9abc-4def-8abc-0123456789ab/com_apple_MobileAsset_SoftwareUpdate/'+'a'*40+'.zip')


def source(product=A, system='iOS', build='23A5318f', name='26.0 beta 6'):
    return dict(osStr=system,version=name,build=build,deviceMap=[product],sources=[],
                released='2025-08-03',devices={product:{'ota':URL}})


def example():
    boards=['D53gAP','D53pAP']
    top=dict(Build='23A5318f',OSVersion='9.9.26.0',SupportedDevices=[A,B],
             SupportedDeviceModels=boards,ReleaseType='Beta')
    item=dict(Build='23A5318f',ProductVersion='26.0',ProductType=A,
              HardwareModel='D53pAP',DeviceClass='iPhone')
    ids=[{'Info':dict(DeviceClass=b.lower(),BuildNumber='23A5318f',
                      Variant='Developer Software Update',RestoreBehavior='Update')} for b in boards]
    manifest=dict(ProductBuildVersion='23A5318f',ProductVersion='26.0',
                  SupportedProductTypes=[A,B],BuildIdentities=ids)
    return top, item, manifest


def validate(product=A,board='d53g',**overrides):
    top,item,manifest=example()
    data=io.BytesIO()
    with ZipFile(data,'w') as bundle:
        bundle.writestr('Info.plist',plistlib.dumps({'MobileAssetProperties':top|overrides.get('top',{})}))
        bundle.writestr('AssetData/Info.plist',plistlib.dumps(item|overrides.get('item',{})))
        bundle.writestr('AssetData/boot/BuildManifest.plist',plistlib.dumps(manifest|overrides.get('manifest',{})))
    with ZipFile(data,'r') as bundle:
        confirm_target(bundle,product,board,'23A5318f','26.0')


class Directory(unittest.TestCase):
    def test_exact_published_device_and_channel(self):
        row=source()
        self.assertTrue(Discovery._usable([row]))
        self.assertEqual(Discovery.records([row],A)[0]['channel'],'beta')
        self.assertFalse(Discovery.records([row],B))
        self.assertFalse(Discovery.records([row|dict(osStr='iPadOS')],A))
        self.assertEqual(cs_releases._by_product([row],[A,B]),{A:[row],B:[]})
        self.assertEqual(cs_releases.version_choice(Discovery.records([row],A)[0])['label'],
                         '26.0 beta 6 · OTA')

    def test_product_and_os_floor(self):
        self.assertTrue(supported_ota_release('18.7.2 RC','22H123'))
        self.assertTrue(supported_ota_release('18.1 beta 4','22B5045g'))
        self.assertTrue(supported_ota_release('28.3 beta 2','25C5100a'))
        for version,build in [('17.7','21H123'),('18.7.2','22A123'),('18.1','23B73'),('26.0','22A88'),
                              ('27.3','25A66'),('28.1','24B123'),('26.x','23A88'),('28.0 beta','other'),
                              ('28.0 Other','25A53'),('18','22H21'),('28.0.0.7','25A12'),(None,None)]:
            with self.subTest(version=version,build=build):
                self.assertFalse(supported_ota_release(version,build))

    def test_invalid_fallback_metadata(self):
        for bad in [dict(delta=True),dict(prerequisiteBuild='23A123'),dict(prerequisiteOSVersion='26.0'),
                    dict(devices={B:{'ota':URL}}),dict(devices=None),dict(devices={A:[]}),
                    dict(deviceMap=None),dict(deviceMap=[B]),dict(sources={}),dict(released='2040-01-03')]:
            self.assertFalse(Discovery.records([source()|bad],A))
        for bad in [URL.replace('https','http'),URL.replace('apple.com','example.org'),URL+'?x=1',
                    URL.replace('patches/','patches/../'),URL.replace('.zip','.ipsw'),'not a link',None,{}]:
            self.assertFalse(valid_ota_url(bad))
            self.assertFalse(Discovery.records([source()|dict(devices={A:{'ota':bad}})],A))

    def test_restore_wins_without_mixing(self):
        link='https://updates.cdn-apple.com/2025SummerSeed/'+A+'_26.0_23A5318f_Restore.ipsw'
        restore=source()|dict(sources=[dict(type='ipsw',deviceMap=[A],links=[dict(url=link)])])
        for rows in ([restore,source()],[source(),restore],[restore]):
            got=Discovery.records(rows,A)
            self.assertEqual(len(got),1)
            self.assertEqual(got[0]['urls'],[link])
        other=source()|dict(devices={A:{'ota':URL.replace('a'*40,'b'*40)}})
        self.assertEqual(len(Discovery.records([source(),other],A)),2)

    def test_future_full_archive_appears_per_product(self):
        models={A:'D53gAP',B:'D53pAP','iPad13,2':'J308AP'}
        rows=[source(A,'iOS','25B5100a','28.1 beta 1'),source('iPad13,2','iPadOS','25B5100a','28.1 beta 1')]
        with patch.object(cs_releases,'_include_local_catalogs'):
            choices=cs_releases.version_lists(models,rows,{})
        self.assertEqual(set(choices),{A,'iPad13,2'})
        for product, options in choices.items():
            self.assertEqual(len(options),1)
            self.assertEqual(options[0]['label'],'28.1 beta 1 · OTA')
            self.assertEqual(options[0]['build'],'25B5100a')


class Manifest(unittest.TestCase):
    def test_exact_device_table_in_future_full_manifests(self):
        from carrier_cdn.tablets import TABLETS, PHONE_BOARDS
        models={**PHONE_BOARDS,**{k:v[0] for k,v in TABLETS.items()}}
        for key,board in models.items():
            with self.subTest(product=key):
                build='25A123'
                version='28.0'
                top=dict(Build=build,OSVersion=version,SupportedDevices=[key],SupportedDeviceModels=[board])
                item=dict(Build=build,ProductVersion=version,ProductType=key,HardwareModel=board,
                          DeviceClass='iPad' if key in TABLETS else 'iPhone')
                info=dict(DeviceClass=board.lower(),BuildNumber=build,
                          Variant='Customer Software Update',RestoreBehavior='Update')
                manifest=dict(ProductBuildVersion=build,ProductVersion=version,
                              SupportedProductTypes=[key],BuildIdentities=[{'Info':info}])
                raw=io.BytesIO()
                with ZipFile(raw,'w') as archive:
                    archive.writestr('Info.plist',plistlib.dumps({'MobileAssetProperties':top}))
                    archive.writestr('AssetData/Info.plist',plistlib.dumps(item))
                    archive.writestr('AssetData/boot/BuildManifest.plist',plistlib.dumps(manifest))
                with ZipFile(raw) as z:
                    confirm_target(z,key,board,build,version)
                    other=next(k for k in models if k!=key and k[:3]==key[:3])
                    with self.assertRaises(DynamicError):
                        confirm_target(z,key,models[other],build,version)
                    with self.assertRaises(DynamicError):
                        confirm_target(z,other,models[other],build,version)

    def test_shared_archive_distinct_update_boards(self):
        validate()
        validate(B,'D53PAP')
        for bad in [dict(product=A,board='D53PAP'),dict(product=B,board='D53gAP'),
                    dict(product='iPhone18,1',board='V53AP'),dict(product='iPad13,2',board='J308AP'),
                    dict(top={'SupportedDevices':[A,A]}),dict(top={'SupportedDevices':[A,'iPad13,2']}),
                    dict(top={'SupportedDeviceModels':['D53gAP','D53gAP']}),
                    dict(top={'SupportedDeviceModels':['D53gAP','V53AP']}),
                    dict(item={'DeviceClass':'iPad'}),dict(item={'ProductType':'iPhone18,1'}),
                    dict(item={'HardwareModel':'V53AP'}),dict(manifest={'SupportedProductTypes':[B,A]})]:
            with self.subTest(case=bad), self.assertRaises(DynamicError):
                validate(**bad)

    def test_delta_and_conflicting_metadata_refused(self):
        for place,key in [('item','Build'),('top','Build'),('manifest','ProductBuildVersion'),
                          ('item','ProductVersion'),('top','OSVersion'),('manifest','ProductVersion')]:
            with self.subTest(place=place,key=key),self.assertRaises(DynamicError):
                validate(**{place:{key:'other'}})
        for place in ('top','item','manifest'):
            for key in ('PrerequisiteBuild','PrerequisiteOSVersion','PrerequisiteProductBuildVersion'):
                with self.subTest(place=place,key=key),self.assertRaises(DynamicError):
                    validate(**{place:{key:'23A123'}})

    def test_beta_update_identity_must_be_unambiguous(self):
        info=example()[2]['BuildIdentities'][0]['Info']
        cases=[[info,info],[],[info|dict(BuildNumber='other')],[info|dict(Variant='Unknown')],
               [info|dict(RestoreBehavior='Erase')],[info|dict(DeviceClass='d53p')],
               [{k:v for k,v in info.items() if k!='BuildNumber'}]]
        for choices in cases:
            with self.subTest(choices=choices),self.assertRaises(DynamicError):
                validate(manifest=dict(BuildIdentities=[{'Info':x} for x in choices]))
        with self.assertRaises(DynamicError):validate(top=dict(ReleaseType='Customer'))
        with self.assertRaises(DynamicError):validate(top=dict(OSVersion='26.0'))

    def test_bounded_input_reads_and_short_input(self):
        class Small(io.BytesIO):
            def read(self,n):
                if not 0<n<=2*MiB:raise AssertionError(n)
                return super().read(min(n,500000))
        raw=b'q'*(7*MiB+11)
        self.assertEqual(_bytes(Small(raw),len(raw)),raw)
        with self.assertRaises(DynamicError):_bytes(Small(b'abc'),4)
        with self.assertRaises(DynamicError):_bytes(Small(b''),8*MiB+1)


if __name__=='__main__':
    unittest.main(verbosity=2)
