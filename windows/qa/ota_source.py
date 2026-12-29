"""OTA is an alternative input format, never a shortcut to package verification."""
import io
import lzma
import plistlib
import struct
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


def mini_bom(*, tablet=False, body=b"demo", fault=None, folder=b"Example.bundle"):
    """Synthetic directory, no carrier files, signatures or installation data."""
    pack=struct.pack
    blocks=[b'', b'', b'']
    def add(data):
        blocks.append(data)
        return len(blocks)-1
    rows=[(0,b'.',2),(1,b'System',2),(2,b'Library',2),(3,b'Carrier Bundles',2),
          (4,b'iPad' if tablet else b'iPhone',2),(5,folder,2),(5,b'12345',3),
          (6,b'carrier.plist',1)]
    if fault=='case':rows.append((6,b'Carrier.plist',1))
    pairs=[]
    for pos,(parent,name,kind) in enumerate(rows,1):
        meta=bytearray(27)
        meta[0]=kind
        if kind==1:
            struct.pack_into('>I',meta,18,len(body))
            struct.pack_into('>I',meta,23,archive.cksum(body))
        if kind==3 and fault!='alias':
            meta+=pack('>I',len(folder)+1)+folder+b'\0'
        ident=add(bytes(meta))
        key=pack('>II',pos,ident)
        value=pack('>I',parent)+name+b'\0'
        if kind==1 and fault=='separator':value=pack('>I',parent)+b'folder/file\0'
        if pos==6:
            if fault=='pair':key=key[:6]
            if fault=='parent':value=value[:3]
        pairs.append(pack('>II',add(key),add(value)))
    blocks[1]=b'tree'+pack('>4I',1,2,512,len(pairs))
    blocks[2]=pack('>HHII',1,len(pairs),2 if fault=='cycle' else 0,0)+b''.join(pairs)
    if fault=='node':blocks[2]=blocks[2][:8]
    names=pack('>IIB',1,1,5)+b'Paths'
    if fault=='label':names=names[:5]
    data=bytearray(32)
    table=pack('>I',len(blocks))
    for block in blocks:
        table+=pack('>II',len(data),len(block))
        data+=block
    data[:32]=b'BOMStore'+pack('>6I',1,len(blocks)-1,len(data),len(table),len(data)+len(table),len(names))
    return bytes(data)+table+names


class DirectoryTree(unittest.TestCase):
    def test_slow_ota_response_does_not_replace_a_newer_image_after_clear_or_switch(self):
        from concurrent.futures import ThreadPoolExecutor
        import threading
        from carrier_cdn import ota
        for action in ('switch','clear'):
            with self.subTest(action=action),ThreadPoolExecutor(1)as executor:
                waiting=threading.Event()
                proceed=threading.Event()
                loads=[]
                def load(*key):
                    image=object()
                    loads.append(image)
                    if len(loads)==1:
                        waiting.set()
                        self.assertTrue(proceed.wait(6))
                    return image
                cached=ota._one_image(load)
                self.addCleanup(cached.cache_clear)
                first=URL,A,'d53g','23A5318f','26.0'
                second=URL,B,'d53p','23A5318f','26.0'
                late=executor.submit(cached,*first)
                try:
                    self.assertTrue(waiting.wait(5))
                    if action=='clear':cached.cache_clear()
                    else:new=cached(*second)
                finally:
                    proceed.set()
                self.assertIs(late.result(6),loads[0])
                if action=='clear':
                    self.assertIsNot(cached(*first),loads[0])
                else:self.assertIs(cached(*second),new)
                self.assertEqual(len(loads),2)


    def test_hot_ota_image_obeys_cancellation_even_when_the_reader_is_reused(self):
        import contextlib
        from carrier_cdn import ipsw,ota
        from carrier_cdn.download_retry import firmware_download,ReadStopped
        remote=type('Transport',(),{'transferred':12,'requests':1})
        args=URL,A,'d53g','23A5318f','26.0'
        ota.open_ota.cache_clear()
        self.addCleanup(ota.open_ota.cache_clear)
        with (patch.object(ipsw,'RemoteRange',side_effect=lambda u:contextlib.nullcontext(remote()))as network,
              patch.object(ipsw,'checked_zip',side_effect=lambda r:contextlib.nullcontext(object())),
              patch('carrier_cdn.pinned_transport.image_session',side_effect=contextlib.nullcontext),
              patch.object(ota,'confirm_target'),patch.object(ota,'collect',return_value=({},{})),
              patch.object(ota,'_index',return_value=({},{}))):
            first=ota.open_ota(*args)
            for _ in range(1000):self.assertIs(ota.open_ota(*args),first)
            with firmware_download(lambda:True,self.fail),self.assertRaises(ReadStopped):
                ota.open_ota(*args)
            self.assertEqual(network.call_count,1)
            fresh=ota.open_ota.__wrapped__(*args)
            self.assertIsNot(fresh,first)
            self.assertIs(ota.open_ota(*args),first)
            self.assertIsNot(ota.open_ota(URL,B,'d53p','23A5318f','26.0'),first)
            self.assertEqual(network.call_count,3)

    def test_ota_idle_lease_expires_without_another_command(self):
        import threading
        from carrier_cdn import ota
        clock=[0]
        timers=[]
        class Timer:
            def __init__(self,wait,run):
                self.wait,self.run,self.cancelled=wait,run,False
            def start(self):timers.append(self)
            def cancel(self):self.cancelled=True
            def finish(self):
                with patch.object(threading,'current_thread',return_value=self):self.run()
        loads=[]
        def action(*args):
            loads.append(1)
            return object()
        with (patch.object(threading,'Timer',Timer),
              patch('time.monotonic',side_effect=lambda:clock[0])):
            cached=ota._one_image(action)
            args=URL,A,'d53g','23A5318f','26.0'
            first=cached(*args)
            clock[0]=ota._OTA_IDLE_SECONDS-3
            for _ in range(800):self.assertIs(cached(*args),first)
            self.assertEqual(len(timers),1)
            clock[0]+=3
            timers[0].finish()
            self.assertEqual(len(timers),2)
            self.assertEqual(timers[1].wait,ota._OTA_IDLE_SECONDS-3)
            clock[0]+=timers[1].wait
            timers[1].finish()
            second=cached(*args)
            self.assertIsNot(second,first)
            self.assertEqual(len(loads),2)
            cached.cache_clear()
            self.assertTrue(timers[2].cancelled)
            third=cached(*args)
            timers[2].finish()
            self.assertIs(cached(*args),third)
            clock[0]+=ota._OTA_IDLE_SECONDS+2
            self.assertIsNot(cached(*args),third)
            cached.cache_clear()
            with patch.object(Timer,'start',side_effect=RuntimeError()):
                self.assertIsNot(cached(*args),cached(*args))


    def test_in_memory_ota_directory_is_not_owned_by_the_last_caller(self):
        from carrier_cdn.ota import OTAImage
        import copy,tempfile
        name='Example.bundle'
        row=dict(bundle=name,files=['Info.plist','carrier.plist'],name='Москва · 📶',
                 override_groups=[['ABC','DEF']],apple_signatures_verified=True)
        document=dict(device=A,build='23A5318f',hardware='d53g',profiles={name:row},
                      resolved_aliases={'00000':name},excluded={'Other.bundle':'unsupported_resource'})
        expected=copy.deepcopy(document)
        payload={name:{'test':b'carrier data'}}
        image=OTAImage(document,payload)
        for owner in ('consumer','original'):
            with self.subTest(owner=owner):
                candidate=image.index() if owner=='consumer' else document
                candidate['hardware']='d53p'
                candidate['profiles'][name]['override_groups'][0].append('wrong')
                candidate['profiles'][name]['files'].clear()
                candidate['profiles'][name]['apple_signatures_verified']=False
                candidate['resolved_aliases'].clear()
                candidate['excluded'].clear()
                self.assertEqual(image.index(),expected)
        with tempfile.TemporaryDirectory(dir=ROOT/'tmp')as folder,patch('carrier_cdn.origin.witness')as seen:
            dest=image.extract_bundle(name,Path(folder)/name)
            self.assertEqual((dest/'test').read_bytes(),b'carrier data')
            seen.assert_called_once_with(A,'23A5318f','d53g',name,payload[name])
            self.assertEqual(image.index(),expected)

    def test_device_subtree_and_alias(self):
        for pad,prefix in ((False,archive.BASE),(True,archive.PAD_BASE)):
            data=mini_bom(tablet=pad)
            self.assertEqual(archive.bom_carriers(data,prefix),{
                'Example.bundle':None,'12345':'Example.bundle',
                'Example.bundle/carrier.plist':(4,archive.cksum(b'demo'))})
            with self.assertRaises(DynamicError):
                archive.bom_carriers(data,archive.BASE if pad else archive.PAD_BASE)

    def test_bom_failures_are_reported_as_catalog_errors(self):
        for fault in ('label','node','pair','parent','alias','case','cycle','separator'):
            with self.subTest(fault=fault),self.assertRaises(DynamicError):
                archive.bom_carriers(mini_bom(fault=fault))
        for name in (b'a/b.bundle',b'..',b'Bad\0.bundle',b'bad;.bundle'):
            with self.subTest(folder=name),self.assertRaises(DynamicError):
                archive.bom_carriers(mini_bom(folder=name))

    def test_incomplete_table_never_returns_partial_rows(self):
        complete=mini_bom()
        for size in range(len(complete)):
            with self.subTest(length=size),self.assertRaises(DynamicError):
                archive.bom_carriers(complete[:size])


def compressed_blocks(blocks):
    return b'pbzx'+struct.pack('>Q',8*MiB)+b''.join(
        struct.pack('>QQ',size,len(block))+block for size,block in blocks)


class Compression(unittest.TestCase):
    def test_native_cksum_vectors_chunks_and_interrupt(self):
        from carrier_cdn.download_retry import firmware_download,ReadStopped
        # Cross-checked with GNU cksum 8.32 in binary mode.
        cases=[b'',b'123456789',bytes(range(256)),b'\x00',b'\xff',b'\r\n\x1a\x00\x93']
        expected=[4294967295,930766865,1313719201,4215202376,3045181057,3352530680]
        for data,crc in zip(cases,expected,strict=True):
            self.assertEqual(archive.cksum(data),crc)
        def remainder(i):
            reg=i<<24
            for _ in range(8):
                reg=((reg<<1)&0xffffffff) ^ (0x04c11db7 if reg&0x80000000 else 0)
            return reg
        table=tuple(map(remainder,range(256)))
        block=bytes(range(256))*1025
        for n in (*range(32),255,256,257,262143,262144,262145):
            data=block[:n]
            reg=0
            for b in data+n.to_bytes((n.bit_length()+7)//8,'little'):
                reg=((reg<<8)&0xffffffff)^table[(reg>>24)^b]
            for view in (data,bytearray(data)):
                self.assertEqual(archive.cksum(view),~reg&0xffffffff,n)
        with firmware_download(lambda:True,self.fail) as policy:
            policy.index=False
            self.assertEqual(archive.cksum(cases[1]),expected[1])
            policy.interrupt_network=True
            with self.assertRaises(ReadStopped):
                archive.cksum(block)

    def decode(self, source):
        return list(archive._pbzx(source))

    def test_selective_limit_means_up_to_24_blocks(self):
        for count in (1,23,24,25):
            data=compressed_blocks([(1,b'a')]*count)
            if count==25:
                stream=io.BytesIO(data)
                with self.assertRaises(DynamicError):
                    self.decode(stream)
                self.assertLess(stream.tell(),len(data))
            else:
                self.assertEqual(self.decode(io.BytesIO(data)),[b'a']*count)

    def test_compressed_headers_can_cross_range_boundary(self):
        class Partial(io.BytesIO):
            def read(self,n):
                return super().read(min(n,3))
        data=b'carriers'*3021
        packed=lzma.compress(data,preset=1)
        raw=compressed_blocks([(len(data),packed),(1,b'a')])
        self.assertEqual(self.decode(Partial(raw)),[data,b'a'])

    def test_short_and_invalid_compressed_streams(self):
        data=b'b'*1200
        packed=lzma.compress(data,preset=1)
        for size,block in ((1200,packed[:-2]),(1199,packed),(1201,packed),
                           (1200,packed+b'xx'),(1200,b'not an XZ stream'*3),(0,b''),(8*MiB+1,b'p')):
            with self.subTest(size=size,packed=len(block)),self.assertRaises(DynamicError):
                self.decode(io.BytesIO(compressed_blocks([(size,block)])))
        header=compressed_blocks([(2,b'1a')])
        for n in range(1,18):
            with self.subTest(short=n),self.assertRaises(DynamicError):
                self.decode(io.BytesIO(header[:12+n]))

    def test_fragmented_reads_fail_if_source_exceeds_request(self):
        class InvalidStream:
            def read(self,n):
                return bytes(n+1)
        with self.assertRaises(DynamicError):
            _bytes(InvalidStream(),2*MiB+1)


def yaa(name,kind=b'F',attributes=b'',body=b''):
    fields=b'TYP1'+kind+b'PATP'+struct.pack('<H',len(name))+name+attributes
    return struct.pack('<4sH',b'YAA1',6+len(fields))+fields+body


class ArchiveEntries(unittest.TestCase):
    def test_inventory_stream_bounds_and_compact_mixed_links(self):
        from zipfile import ZipInfo
        class FakeArchive:
            data=b'1234'
            def getinfo(self,name):
                part=ZipInfo(name)
                part.file_size=part.compress_size=4
                return part
            def open(self,part):
                return io.BytesIO(self.data)
        fake=FakeArchive()
        self.assertEqual(archive.member(fake,'index',4),b'1234')
        for sample in (b'',b'123',b'12345'):
            fake.data=sample
            with self.subTest(length=len(sample)),self.assertRaises(DynamicError):
                archive.member(fake,'index',10)
        for prefix in (archive.BASE,archive.PAD_BASE):
            rows={'A.bundle/info':(5,15),'A.bundle/file':(5,15)}
            source=b'='+prefix+b'A.bundle/info'
            alias=b'+'+prefix+b'A.bundle/file'
            expected={'A.bundle/file':'A.bundle/info'}
            for newline in (b'\r\n',b'\r',b'\n'):
                data=newline.join((source,b'',b'ignored=stuff',b'bad'+alias,alias))
                self.assertEqual(archive.hardlinks(data,rows,prefix),expected)
                with self.assertRaises(DynamicError):
                    archive.hardlinks(newline.join((source,b'=elsewhere',alias)),rows,prefix)
                with self.assertRaises(DynamicError):
                    archive.hardlinks(newline.join((source,alias,alias)),rows,prefix)

    def test_long_ota_read_phases_obey_the_download_stop_flag(self):
        from carrier_cdn import ota
        from carrier_cdn.download_retry import firmware_download,ReadStopped
        sample=compressed_blocks([(4,b'demo')])
        bom=mini_bom()
        doc=io.BytesIO()
        with ZipFile(doc,'w') as z:
            z.writestr('inventory',b'12345')
        doc.seek(0)
        with ZipFile(doc) as z, firmware_download(lambda:True,lambda _:None) as policy:
            policy.index=False
            policy.interrupt_network=True
            for name,read in (
                ('ZIP',lambda:archive.member(z,'inventory',16)),
                ('BOM',lambda:archive.bom_carriers(bom)),
                ('links',lambda:archive.hardlinks(b'#',{})),
                ('bytes',lambda:archive._bytes(io.BytesIO(b'a'),1)),
                ('PBZX',lambda:list(archive._pbzx(io.BytesIO(sample)))),
                ('scan',lambda:archive._scan(io.BytesIO(),{},{},set(),{})),
                ('listing',lambda:ota._index({'Example.bundle':None},{})),
            ):
                with self.subTest(name=name),self.assertRaises(ReadStopped):
                    read()
            policy.interrupt_network=False
            self.assertEqual(archive.member(z,'inventory',16),b'12345')
            self.assertEqual(list(archive._pbzx(io.BytesIO(sample))),[b'demo'])
        # A long run of non-carrier paths can be served entirely from RAM.
        done=[]
        skipped=yaa(b'outside',b'D')*4096
        raw=compressed_blocks([(len(skipped),skipped)])
        original=archive._entry
        def count(inp):
            done.append(None)
            return original(inp)
        with patch.object(archive,'_entry',count),firmware_download(lambda:len(done)>=7,self.fail):
            with self.assertRaises(ReadStopped):
                archive._scan(io.BytesIO(raw),{},{},set(),{})
        self.assertLessEqual(len(done),256)

    def test_partial_first_stream_is_never_the_complete_inventory(self):
        # iOS 18.7.8 (22H352), D17AP and D63AP: only 203 of 683
        # complete profiles in .000. Both .029 and .028 are required.
        # No Apple files in this fixture. Keep ZIP, PBZX, YAA, checksums
        # and member selection real, substitute just the parsed directory.
        names=[f'Example{i:03}.bundle/carrier.plist' for i in range(683)]
        bodies={k:struct.pack('<I',i) for i,k in enumerate(names)}
        rows={k:(4,archive.cksum(body)) for k,body in bodies.items()}
        def part(keys,prefix):
            data=b"".join(yaa(prefix+k.encode(),b'F',b'DATA\x04\x00',bodies[k]) for k in keys)
            if not data:data=yaa(b"outside",b"D")
            return compressed_blocks([(len(data),data)])
        def trial(last,omit,tablet=False):
            prefix=archive.PAD_BASE if tablet else archive.BASE
            members={0:names[:203],29:names[203:last],28:names[last:]}
            buf=io.BytesIO()
            with ZipFile(buf,'w') as z:
                z.writestr('AssetData/post.bom',b'bom')
                z.writestr('AssetData/payloadv2/links.txt',b'\n')
                for i in range(30):
                    keys=members.get(i,[]) if i!=omit else []
                    z.writestr(f'AssetData/payloadv2/payload.{i:03}',part(keys,prefix))
            buf.seek(0)
            with ZipFile(buf) as z, patch.object(archive,"bom_carriers",return_value=rows):
                return collect(z,lambda _:None,tablet=tablet)
        for last in (204,682):
            with self.subTest(last=last):
                self.assertEqual(trial(last,None),(rows,bodies))
                for omit in (0,28,29):
                    with self.assertRaises(DynamicError):trial(last,omit)
        self.assertEqual(trial(204,None,True),(rows,bodies))
        with self.assertRaises(DynamicError):trial(682,28,True)

    def scan(self,payload,tablet=False,split=0):
        prefix=archive.PAD_BASE if tablet else archive.BASE
        rows=archive.bom_carriers(mini_bom(tablet=tablet),prefix)
        remaining={key for key,v in rows.items() if isinstance(v,tuple)}
        size=split or len(payload)
        fragments=[payload[i:i+size] for i in range(0,len(payload),size)]
        raw=compressed_blocks([(len(x),x) for x in fragments])
        files={}
        archive._scan(io.BytesIO(raw),rows,files,remaining,{},prefix)
        self.assertFalse(remaining)
        return files

    def test_scoped_link_matches_tree_in_both_payloads(self):
        for pad,prefix in ((False,archive.BASE),(True,archive.PAD_BASE)):
            payload=yaa(b'outside',b'D')+yaa(prefix+b'Example.bundle',b'D')
            payload+=yaa(prefix+b'12345',b'L',b'LNKP\x0e\x00Example.bundle')
            payload+=yaa(prefix+b'Example.bundle/carrier.plist',b'F',b'DATA\x04\x00',b'demo')
            for split in (0,15,37,77):
                result=self.scan(payload,pad,split)
                self.assertEqual(result,{'Example.bundle/carrier.plist':b'demo'})

    def test_ambiguous_link_or_metadata_never_supplies_a_file(self):
        valid=yaa(archive.BASE+b'Example.bundle/carrier.plist',b'F',b'DATA\x04\x00',b'demo')
        link=b'LNKP\x0e\x00Example.bundle'
        for field in (link[:4],link[:5],link[:-1],link+link,b'LNKP\x0c\x00Other.bundle',b''):
            with self.subTest(field=field),self.assertRaises(DynamicError):
                self.scan(yaa(archive.BASE+b'12345',b'L',field)+valid)
        for prefix in (yaa(archive.BASE+b'\xff',b'D'),yaa(archive.BASE+b'Example.bundle',b'D',link),
                       yaa(archive.BASE+b'Example.bundle',b'D',b'UID1\x00UID1\x01'),
                       yaa(archive.BASE+b'Example.bundle',b'D',b'MOD4\x01'),
                       yaa(archive.BASE+b'Example.bundle',b'D',b'DATA\x00\x00')):
            with self.subTest(prefix=prefix[-18:]),self.assertRaises(DynamicError):
                self.scan(prefix+valid)
        with self.assertRaises(DynamicError):self.scan(valid[:-1]+b'x')


class BadManifest(unittest.TestCase):
    def test_bad_optional_identity_must_not_look_absent(self):
        top,item,manifest=example()
        for bad in (False,0,{},[]):
            for source in ('top','item','manifest'):
                with self.subTest(value=bad,where=source),self.assertRaises(DynamicError):
                    validate(**{source:{'PrerequisiteBuild':bad}})
        for value in ('meta',1,False,b'not a record',{}, {'Info':'not a record'}):
            identities=manifest['BuildIdentities']+[value]
            with self.subTest(value=value),self.assertRaises(DynamicError):
                validate(manifest={'BuildIdentities':identities})

    def test_unreadable_or_ambiguous_documents(self):
        from carrier_cdn.ota import _plist
        for data in (b'not a document',b'bplist00',b'<plist><dict>',b'',plistlib.dumps([]),
                     b'<plist><dict><key>Build</key><string>A</string>'
                     b'<key>Build</key><string>B</string></dict></plist>'):
            with self.subTest(prefix=data[:12]),self.assertRaises(DynamicError):
                _plist(data)
        for fmt in (plistlib.FMT_XML,plistlib.FMT_BINARY):
            full={'a':{'b':123},'c':True}
            self.assertEqual(full,_plist(plistlib.dumps(full,fmt=fmt)))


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
