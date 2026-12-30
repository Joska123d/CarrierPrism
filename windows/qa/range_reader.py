"""Offline contract of the selective Apple download. No device or network."""
from email.message import Message
from contextlib import contextmanager
from pathlib import Path
from unittest.mock import patch
import io
import os
import sys
import unittest
from urllib.error import HTTPError

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/"engine"),str(ROOT/"engine/lib")]
os.environ.update(CARRIER_CDN_OFFLINE="1",USBMUXD_SOCKET_ADDRESS="127.0.0.1:0")
from carrier_cdn import ipsw,download_retry as retry
from carrier_cdn.errors import DynamicError


TAG='"build-a"'
URL="https://updates.cdn-apple.com/test.ipsw"


class Reply(io.BytesIO):
    def __init__(self,body=b"x",*,start=0,tag=TAG,status=206,size=1,total=1000,add=(),skip=()):
        super().__init__(body)
        self.reads=[]
        self.headers=Message()
        self.status=status
        fields={"Content-Length":str(size),"Content-Range":f"bytes {start}-{start+size-1}/{total}","ETag":tag}
        for key,value in fields.items():
            if key not in skip and value is not None:self.headers[key]=value
        for key,value in add:self.headers[key]=value

    def read(self,n=-1):
        self.reads.append(n)
        return super().read(n)

    read1=read


class Stream(Reply):
    def __init__(self,*args,split=8192,fail_at=-1,on_read=lambda:None,**kwargs):
        super().__init__(*args,**kwargs)
        self.fail_at=fail_at
        self.split=split
        self.on_read=on_read

    def read1(self,n=-1):
        if self.tell()==self.fail_at:raise TimeoutError("interrupted chunk")
        part=super().read(min(n,self.split))
        if part:self.on_read()
        return part


class Ranges(unittest.TestCase):
    def setUp(self):
        self.requests=[]
        self.answers=[]
        self.checked=[]
        self.enterContext(patch.object(ipsw,"apple_open",self.get))
        self.enterContext(patch.object(retry,"_pause",return_value=None))
        self.enterContext(ipsw.observe_ranges(self.checked.append))
        self.enterContext(retry.firmware_download(lambda:False,lambda msg:None))

    def get(self,url,headers):
        self.assertEqual(URL,url)
        self.requests.append(dict(headers))
        reply=self.answers.pop(0)
        if isinstance(reply,Exception):raise reply
        return reply

    def reader(self,*items,tag=TAG):
        self.answers=[Reply(tag=tag),*items]
        stream=self.enterContext(ipsw.RemoteRange(URL))
        stream.seek(24)
        return stream

    def test_budget_has_one_bounded_reopen_for_a_reused_reader_only(self):
        import tempfile
        from carrier_cdn import origin
        from gui_backend import BatchBundleFetcher
        target=dict(product="iPhone14,7",build="24C101",version="27.3.1",hardware="D27AP")
        for cause in ("sent","requested","explicit","text","fresh","both"):
            with self.subTest(cause=cause),tempfile.TemporaryDirectory() as space:
                self.requests.clear()
                self.answers=[Reply(total=1<<20)]
                stream=self.enterContext(ipsw.RemoteRange(URL))
                if cause=="sent":stream.transferred=ipsw.MAX_TRANSFER
                else:stream._requested=ipsw.MAX_TRANSFER
                calls=[]
                image=object.__new__(ipsw.AEAImage)
                image._partitions=(0,1<<20)
                image.manifest=target
                image.read_plain=lambda offset,n: stream.read(n)
                class Fresh:
                    def extract_bundle(self,bundle,destination):
                        destination.mkdir()
                        return destination
                class Old:
                    def extract_bundle(self,bundle,destination):
                        if cause=="explicit":stream.read(1)
                        if cause=="text":raise DynamicError("IPSW transfer budget exceeded")
                        return image.extract_bundle(bundle,destination)
                @contextmanager
                def opening(*args):
                    calls.append(args[0])
                    yield (Old() if cause in ("both","fresh") else Fresh()),None
                batch=BatchBundleFetcher(target)
                batch.urls=(URL,)
                if cause!="fresh":batch.url,batch.image=URL,Old()
                try:
                    with patch.object(ipsw.tempfile,"gettempdir",return_value=space),patch.object(origin,"apple_image",opening):
                        def fetch():
                            return batch(device=target["product"],hardware="D27AP",build=target["build"],
                                version=target["version"],bundle="Sample.bundle",identifier="Sample")
                        if cause in ("sent","requested","explicit"):
                            result=fetch()
                            self.assertTrue(Path(result).is_dir())
                        else:
                            with self.assertRaises(ipsw.PackageReadError):fetch()
                            self.assertFalse(any(Path(space).iterdir()))
                    self.assertEqual([] if cause=="text" else [URL],calls)
                    self.assertEqual(1,len(self.requests))
                finally:
                    batch.close()

    def test_exact_bytes_and_end(self):
        r=self.reader(Reply(b"abc",start=24,size=3),Reply(b"de",start=998,size=2))
        self.assertEqual(b"abc",r.read(3))
        self.assertEqual(27,r.tell())
        self.assertEqual(998,r.seek(-2,io.SEEK_END))
        self.assertEqual(b"de",r.read(9))
        self.assertEqual(b"",r.read())
        self.assertEqual(1000,r.tell())
        self.assertEqual([3,2],self.checked)
        self.assertEqual([{"Range":"bytes=0-0"},{"Range":"bytes=24-26","If-Match":TAG},
                          {"Range":"bytes=998-999","If-Match":TAG}],self.requests)
        self.assertEqual((r.requests,r.transferred),(2,5))

    def test_bad_position_does_not_move_reader(self):
        r=self.reader()
        for x,y in [(-1,0),(-27,1),(-1001,2),(2,-1),(1,3)]:
            with self.subTest(x=x,y=y):
                with self.assertRaises((DynamicError,ValueError)):r.seek(x,y)
                self.assertEqual(24,r.tell())
        self.assertEqual(1,len(self.requests))

    def test_closed_means_no_more_download(self):
        r=self.reader(Reply(b"x",start=24));r.close()
        for action in (r.tell,lambda:r.read(1),lambda:r.seek(0)):
            with self.subTest(action=action),self.assertRaises(ValueError):action()
        self.assertEqual(1,len(self.requests))

    def test_bad_headers_before_body(self):
        for kwargs in (
            dict(status=200),dict(start=23),dict(total=999),dict(tag='"other"'),
            dict(tag='W/'+TAG),dict(tag=None),
            dict(add=[('Content-Range','bytes 24-25/500')]),
            dict(add=[('Content-Length','3')]),dict(add=[('ETag','"x"')]),
            dict(add=[('Content-Encoding','gzip')]),dict(add=[('Transfer-Encoding','chunked')]),
            dict(skip=['Content-Length'],add=[('Content-Length','3')]),
            dict(skip=['Content-Length'],add=[('Content-Length','-2')]),
            dict(skip=['Content-Length'],add=[('Transfer-Encoding','compress')])):
            with self.subTest(kwargs=kwargs):
                options=dict(start=24,size=2)
                options.update(kwargs)
                bad=Reply(b"ab",**options)
                r=self.reader(bad)
                with self.assertRaises(DynamicError):r.read(2)
                self.assertEqual(24,r.tell())
                self.assertTrue(bad.closed)
                self.assertFalse(bad.reads)
                self.assertEqual((0,0),(r.transferred,r.requests))
        self.assertEqual([],self.checked)

    def test_bad_probe_cannot_seed_a_validator(self):
        for kwargs in (
            dict(status=200),dict(total=0),dict(total=1<<41),dict(start=1),
            dict(tag='not-quoted'),dict(tag='*'),dict(tag='W/abc'),
            dict(tag='"a", "b"'),dict(tag='"a\nb"'),dict(tag='"'+'a'*2048+'"'),
            dict(add=[('Content-Range','bytes 0-0/5')]),
            dict(add=[('ETag','"bad"')]),
            dict(add=[('Content-Length','0')]),dict(add=[('Content-Encoding','br')])):
            with self.subTest(kwargs=kwargs):
                self.answers=[Reply(**kwargs)]
                with self.assertRaises(DynamicError):ipsw.RemoteRange(URL)
        self.assertEqual([],self.checked)

    def test_single_chunked_and_optional_etag(self):
        for tag in (None,'W/"weak"',TAG):
            with self.subTest(tag=tag):
                r=self.reader(Reply(b"ok",start=24,tag=tag,size=2,skip=['Content-Length'],
                                    add=[('Transfer-Encoding','chunked')]),tag=tag)
                self.assertEqual(b"ok",r.read(2))
                self.assertEqual(tag==TAG,'If-Match' in self.requests[-1])

    def test_strong_object_resumes_only_the_unread_tail(self):
        prefix=Stream(b'abcd',start=24,size=10,split=2,fail_at=4)
        short=Reply(b'efg',start=28,size=6)
        r=self.reader(prefix,short,Reply(b'hij',start=31,size=3))
        self.assertEqual(b'abcdefghij',r.read(10))
        self.assertEqual([x['Range'] for x in self.requests[1:]],['bytes=24-33','bytes=28-33','bytes=31-33'])
        self.assertTrue(all(x['If-Match']==TAG for x in self.requests[1:]))
        self.assertEqual((r.tell(),r.transferred,r._requested,r.requests),(34,10,19,1))
        self.assertTrue(prefix.closed and short.closed)
        self.assertEqual(self.checked,[10])

    def test_weak_or_absent_validator_cannot_mix_parts(self):
        for tag in (None,'W/"weak"'):
            with self.subTest(tag=tag):
                r=self.reader(Reply(b"old",start=24,size=6,tag=tag),
                              Reply(b"new123",start=24,size=6,tag=tag),tag=tag)
                self.assertEqual(b"new123",r.read(6))
                self.assertEqual(self.requests[-1],{"Range":"bytes=24-29"})
                self.assertEqual((r.transferred,r._requested),(6,12))

    def test_ambiguous_end_restarts_whole_get(self):
        for prefix in [Reply(b'part',start=24,size=8,skip=['Content-Length'],add=[('Transfer-Encoding','chunked')]),
                       Stream(b'12345678',start=24,size=8,fail_at=8)]:
            with self.subTest(prefix=prefix):
                r=self.reader(prefix,Reply(b'abcdefgh',start=24,size=8))
                self.assertEqual(b'abcdefgh',r.read(8))
                self.assertEqual('bytes=24-31',self.requests[-1]['Range'])

    def test_no_public_prefix_after_bad_suffix(self):
        for bad in (Reply(b'ef',start=28,size=2,total=1111),Reply(b'ef',start=28,size=2,tag='"new"'),
                    Reply(b'ef',start=28,size=2,tag=None),Reply(b'ef',start=24,size=2),
                    Reply(b'efx',start=28,size=2),Reply(b'ef',start=28,size=2,status=200)):
            with self.subTest(bad=bad):
                r=self.reader(Reply(b'abcd',start=24,size=6),bad)
                with self.assertRaises(DynamicError):r.read(6)
                self.assertEqual((24,0,0),(r.tell(),r.transferred,r.requests))
                self.assertEqual('bytes=28-29',self.requests[-1]['Range'])
                self.assertEqual(self.checked,[])

    def test_endless_suffixes_do_not_extend_retry_budget(self):
        r=self.reader(*(Reply(bytes([start]),start=start,size=36-start) for start in range(24,28)))
        with self.assertRaises(retry.FirmwareUnavailable):r.read(12)
        self.assertEqual((24,0,0),(r.tell(),r.requests,r.transferred))
        self.assertEqual((4,1,33),(len(self.requests),len(self.answers),r._requested))
        self.assertEqual([],self.checked)

    def fragmented(self,parts,*,tag=TAG,full=897*1024):
        body=(bytes(range(251))*(full//251+1))[:full]
        self.answers=[Reply(total=full+24,tag=tag)]
        offset=0
        for size in parts:
            if isinstance(size,Exception):
                self.answers.append(size)
                continue
            self.answers.append(Stream(body[offset:offset+size],start=offset+24,
                                       size=full-offset,total=full+24,tag=tag,
                                       fail_at=size if size<full-offset else -1))
            if tag==TAG:offset+=size
        r=self.enterContext(ipsw.RemoteRange(URL))
        r.seek(24)
        return r,body

    def test_slow_catalog_keeps_progress_without_spending_outage_retries(self):
        events=[]
        with retry.firmware_download(lambda:False,events.append) as policy:
            r,body=self.fragmented([1<<17,TimeoutError(),1<<16,1<<17,1<<17,897<<10])
            self.assertEqual(body,r.read(len(body)))
            self.assertEqual(policy.remaining,7)
            self.assertEqual(policy.resumes,12)
        self.assertEqual([len(body)],self.checked)
        self.assertEqual([q['Range'] for q in self.requests[1:]],[
            f'bytes={24+65536*i}-{len(body)+23}' for i in [0,2,2,3,5,7]])
        self.assertTrue(all(q['If-Match']==TAG for q in self.requests[1:]))
        self.assertEqual(4,sum('Продолжим' in m for m in events))
        self.assertEqual(1,sum('восстановлена' in m for m in events))
        self.assertFalse(any(URL in m for m in events))

    def test_tiny_segments_and_weak_validators_never_buy_resumes(self):
        for tag,n in ((TAG,65535),(None,131072),('W/"weak"',131072)):
            with self.subTest(tag=tag),retry.firmware_download(lambda:False,lambda msg:None) as policy:
                self.requests.clear()
                r,body=self.fragmented([n]*3+[897<<10],tag=tag)
                with self.assertRaises(retry.FirmwareUnavailable):r.read(len(body))
                self.assertEqual((4,6,16,24,0),(len(self.requests),policy.remaining,policy.resumes,r.tell(),r.transferred))
                self.assertEqual([],self.checked)

    def test_resume_limit_is_local_and_global(self):
        for remaining,limit in ((16,4),(1,1),(0,0)):
            with self.subTest(remaining=remaining),retry.firmware_download(lambda:False,lambda msg:None) as policy:
                self.requests.clear()
                policy.resumes=remaining
                r,body=self.fragmented([65536]*8)
                with self.assertRaises(retry.FirmwareUnavailable):r.read(len(body))
                self.assertEqual((limit+4,6,remaining-limit,24,0),
                                 (len(self.requests),policy.remaining,policy.resumes,r.tell(),r.transferred))
                self.assertEqual([],self.checked)

    def test_resume_does_not_override_http_delay_or_stop(self):
        headers=Message()
        headers['Retry-After']='90'
        with retry.firmware_download(lambda:False,lambda msg:None) as policy:
            r,body=self.fragmented([131072,HTTPError(URL,429,"",headers,None),897<<10])
            with self.assertRaises(retry.FirmwareUnavailable):r.read(len(body))
            self.assertEqual((3,8,15,24),(len(self.requests),policy.remaining,policy.resumes,r.tell()))
        events=[]
        with retry.firmware_download(lambda:bool(events),events.append):
            self.requests.clear()
            r,body=self.fragmented([131072,897<<10])
            with self.assertRaises(retry.ReadStopped):r.read(len(body))
            self.assertEqual((2,24,[]),(len(self.requests),r.tell(),self.checked))

    def test_cancel_during_one_response_stops_next_chunk(self):
        calls=[]
        with retry.firmware_download(lambda:bool(calls),lambda line:None):
            part=Stream(b"abcdefgh",start=24,size=8,split=1,on_read=lambda:calls.append(1))
            r=self.reader(part)
            with self.assertRaises(retry.ReadStopped):r.read(8)
            self.assertTrue(part.closed)
            self.assertEqual((24,0,[1],2),(r.tell(),r.transferred,calls,len(self.requests)))
            self.assertEqual([],self.checked)

    def test_completed_package_mode_retains_cooperative_stop(self):
        calls=[]
        with retry.firmware_download(lambda:bool(calls),lambda line:None) as policy:
            policy.index=False
            r=self.reader(Stream(b"abc",start=24,size=3,split=1,on_read=lambda:calls.append(1)))
            self.assertEqual(b"abc",r.read(3))
            self.assertEqual(3,len(calls))
            self.assertEqual([3],self.checked)

    def test_interactive_download_interrupts_uncommitted_range_only(self):
        calls=[]
        with retry.firmware_download(lambda:bool(calls),self.fail) as policy:
            policy.index=False
            policy.interrupt_network=True
            part=Stream(b'abc',start=24,size=3,split=1,on_read=lambda:calls.append(1))
            r=self.reader(part)
            with self.assertRaises(retry.ReadStopped):r.read(3)
            self.assertTrue(part.closed)
            self.assertEqual((24,0,[1],2,[]),(r.tell(),r.transferred,calls,len(self.requests),self.checked))
            retry.check_read() # Local receipt / rollback bookkeeping may finish.
            with self.assertRaises(retry.ReadStopped):retry.read_firmware(self.fail)

    def test_stalled_reads_can_resume_only_a_validated_suffix(self):
        for tag,length,expected in ((TAG,True,29),(TAG,False,24),(None,True,24),('W/"weak"',True,24)):
            with self.subTest(tag=tag,length=length),retry.firmware_download(lambda:False,lambda _:None):
                clock=[0]
                def slow():clock[0]+=9
                self.requests.clear()
                self.checked.clear()
                body=bytes(range(160))
                initial=Stream(body,start=24,size=len(body),tag=tag,split=1,on_read=slow,
                               skip=() if length else ('Content-Length',))
                tail=body[expected-24:]
                end=Reply(tail,start=expected,size=len(tail),tag=tag)
                stream=self.reader(initial,end,tag=tag)
                with patch.object(ipsw.time,'monotonic',lambda:clock[0]):
                    self.assertEqual(stream.read(len(body)),body)
                self.assertEqual([len(body)],self.checked)
                self.assertEqual([q['Range'] for q in self.requests[1:]],['bytes=24-183',f'bytes={expected}-183'])
                self.assertTrue(initial.closed and end.closed)
        self.checked.clear()
        slow_parts=[Stream(b'x'*160,start=24,size=160,tag=None,split=1,on_read=slow) for _ in range(3)]
        stream=self.reader(*slow_parts,tag=None)
        with patch.object(ipsw.time,'monotonic',lambda:clock[0]),self.assertRaises(retry.FirmwareUnavailable):
            stream.read(160)
        self.assertTrue(all(x.closed for x in slow_parts))
        self.assertEqual((24,0,[]),(stream.tell(),stream.transferred,self.checked))

    def test_slow_download_can_be_stopped_from_progress(self):
        events=[]
        clock=[0]
        def next_chunk():
            clock[0]+=2
        with patch.object(ipsw.time,"monotonic",lambda:clock[0]),\
             retry.firmware_download(lambda:bool(events),events.append):
            part=Stream(b"x"*16384,start=24,size=16384,total=30000,split=1024,on_read=next_chunk)
            self.answers=[Reply(total=30000),part]
            r=self.enterContext(ipsw.RemoteRange(URL))
            r.seek(24)
            with self.assertRaises(retry.ReadStopped):r.read(16384)
        self.assertEqual(3,len(part.reads))
        self.assertEqual([],self.checked)
        self.assertEqual(1,len(events))
        self.assertIn("3 из 16",events[0])
        self.assertNotIn(URL,events[0])
        self.assertEqual((24,0),(r.tell(),r.transferred))

    def test_transfer_limit_also_binds_an_incomplete_get(self):
        r=self.reader(Reply(b"old",start=24,size=6),Reply(b'123',start=27,size=3))
        r._requested=ipsw.MAX_TRANSFER-8
        with self.assertRaisesRegex(DynamicError,"transfer budget"):r.read(6)
        self.assertEqual(2,len(self.requests))
        self.assertEqual((24,0,[]),(r.tell(),r.transferred,self.checked))

    def test_same_size_truncation_not_reused_by_caller_after_failure(self):
        r=self.reader(Reply(b"old",start=24,size=6),Reply(b'123',start=27,size=3,tag='"other"'),
                      Reply(b'new456',start=24,size=6))
        with self.assertRaises(DynamicError):r.read(6)
        self.assertEqual(b'new456',r.read(6))
        self.assertEqual('bytes=24-29',self.requests[-1]['Range'])
        self.assertEqual([6],self.checked)


    def failed_image(self,mode):
        from carrier_cdn import origin,probe
        self.answers=[Reply(total=1<<20),*[TimeoutError("test only") for _ in range(3)]]
        def index():
            if mode=="native":
                # Exercise the actual pyfsapfs callback boundary. The first
                # read fails before any filesystem bytes are available.
                image=object.__new__(ipsw.AEAImage)
                image._partitions=(0,1<<20)
                def read(offset,n):
                    remote.seek(offset)
                    return remote.read(n)
                image.read_plain=read
                image.container()
                raise AssertionError("no image")
            try:remote.read(8)
            except retry.ReadStopped:raise OSError("native error") from None
            except retry.FirmwareUnavailable:
                if mode=="mask":raise OSError("native error") from None
                if mode=="trust":raise ipsw.IntegrityError("authentication failure")
                if mode=="disk":raise ipsw.PackageStorageError("space")
            return {"profiles":{}}
        @contextmanager
        def opening(url,*args):
            nonlocal remote
            with ipsw.RemoteRange(url) as remote:
                class Image:pass
                obj=Image()
                obj.index=index
                yield obj,remote
        remote=None
        with patch.object(origin,"apple_image",opening),patch.object(ipsw.Discovery,"find",return_value={"urls":[URL]}), \
                patch.object(probe,"assess") as assess,patch.object(ipsw,"network_disabled",new=lambda:False):
            try:
                return ipsw.fetch_index(device="iPhone18,1",hardware="V53AP",build="24C69",version="27.3")
            finally:
                if mode=="swallow":assess.assert_not_called()

    def test_native_io_exception_does_not_hide_transport_reason(self):
        with self.assertRaises(retry.FirmwareUnavailable)as fault:self.failed_image("native")
        self.assertEqual("source-timeout",fault.exception.public_code)
        self.assertEqual(4,len(self.requests))

    def test_no_catalog_after_masked_or_suppressed_read_error(self):
        for mode in ("mask","swallow"):
            with self.subTest(mode=mode):
                with self.assertRaises(retry.FirmwareUnavailable)as fault:
                    self.failed_image(mode)
                self.assertEqual("source-timeout",fault.exception.public_code)

    def test_native_io_cancellation_precedes_network_hint(self):
        with retry.firmware_download(lambda:bool(self.requests),lambda msg:None),self.assertRaises(retry.ReadStopped):
            self.failed_image("cancel")

    def test_explicit_integrity_or_storage_failure_is_not_reclassified(self):
        for mode,kind in (("trust",ipsw.IntegrityError),("disk",ipsw.PackageStorageError)):
            with self.subTest(mode=mode),self.assertRaises(kind):self.failed_image(mode)

    def test_scoped_reader_is_unique_and_normal_io_errors_remain_io(self):
        attempts=ipsw.catalog_attempt
        self.assertIsNone(attempts.bind(URL))
        with self.assertRaisesRegex(OSError,"unrelated"):
            with attempts.inventory(URL) as first:
                self.assertIsNone(attempts.bind(URL+"other"))
                self.assertIs(first,attempts.bind(URL))
                self.assertIsNone(attempts.bind(URL))
                with self.assertRaises(retry.FirmwareUnavailable):
                    with attempts.inventory(URL) as nested:
                        self.assertIs(nested,attempts.bind(URL))
                        nested.reason="timeout"
                first.check()
                raise OSError("unrelated")
        self.assertIsNone(attempts.bind(URL))


PUBLIC=(("Cache-Control","max-age=604800, public"),)
TARGET=("iPad17,2","J818AP","24C69","27.3")


class PartitionReader(unittest.TestCase):
    """A failed APFS request must not advance the next read or cross the partition."""
    class Index:
        def __init__(self,value):self.value=value
        def __index__(self):return self.value

    def setUp(self):
        self.calls=[]
        self.image=object.__new__(ipsw.AEAImage)
        self.image._partitions=(4,8)
        def fetch(start,count):
            self.calls.append((start,count))
            self.assertTrue(4<=start<start+count<=12)
            return b"----abcdefgh++++"[start:start+count]
        self.image.read_plain=fetch
        self.reader=self.image.apfs_reader()
        self.addCleanup(self.reader.close)

    def test_rejected_seek_keeps_position_and_next_read(self):
        f=self.reader
        for value,origin in ((-1,0),(-4,1),(-9,2)):
            with self.subTest(origin=origin):
                f.seek(3)
                with self.assertRaises(DynamicError):f.seek(value,origin)
                self.assertEqual(3,f.tell())
                self.assertEqual(b"de",f.read(2))
        self.assertEqual([(7,2)]*3,self.calls)

    def test_invalid_origin_and_fractional_requests_are_atomic(self):
        f=self.reader
        f.seek(4)
        for origin in (-4,-3,-2,-1,3,4,10**25):
            with self.subTest(origin=origin):
                with self.assertRaises(ValueError):f.seek(1,origin)
                self.assertEqual(4,f.tell())
        for call in (lambda:f.seek(1.5),lambda:f.seek(1,0.0),lambda:f.read(1.5)):
            with self.assertRaises(TypeError):call()
            self.assertEqual(4,f.tell())
        self.assertEqual([],self.calls)

    def test_index_values_and_none_respect_both_partition_edges(self):
        f=self.reader
        self.assertEqual(1,f.seek(self.Index(1),self.Index(io.SEEK_SET)))
        self.assertEqual(b"bc",f.read(self.Index(2)))
        self.assertEqual(2,f.seek(-1,io.SEEK_CUR))
        self.assertEqual(b"cdefgh",f.read(None))
        self.assertEqual(b"",f.read(1))
        self.assertEqual(6,f.seek(-2,io.SEEK_END))
        self.assertEqual(b"gh",f.read(100))
        self.assertEqual([(5,2),(6,6),(10,2)],self.calls)

    def test_terminal_reads_and_recovery_from_beyond_end(self):
        f=self.reader
        self.assertTrue(f.readable() and f.seekable())
        self.assertEqual(8,f.get_size())
        self.assertEqual(b"",f.read(0))
        self.assertEqual(13,f.seek(5,io.SEEK_END))
        self.assertEqual(b"",f.read())
        self.assertEqual(13,f.tell())
        self.assertFalse(self.calls)
        self.assertEqual(0,f.seek(-13,io.SEEK_CUR))
        self.assertEqual(b"abcdefgh",f.read(-2))

    def test_closed_stream_cannot_be_reused(self):
        f=self.reader
        f.close()
        for op in (f.tell,f.readable,f.seekable,f.get_size,lambda:f.seek(0),f.read,lambda:f.read(0)):
            with self.subTest(op=op):
                with self.assertRaises(ValueError):op()
        self.assertFalse(self.calls)

    def test_read_cap_is_applied_before_fetch(self):
        self.image._partitions=(4,(16<<20)+4)
        with self.image.apfs_reader() as f:
            f.seek(1)
            with self.assertRaises(DynamicError):f.read()
            self.assertEqual(1,f.tell())
            self.assertFalse(self.calls)
            self.assertEqual(b"b",f.read(1))

    def test_failed_fetch_keeps_position_and_short_data_is_not_accepted(self):
        f=self.reader
        f.seek(3)
        with patch.object(self.image,"read_plain",side_effect=OSError("interrupted")):
            with self.assertRaises(OSError):f.read(2)
        self.assertEqual(3,f.tell())
        for reply in (b"",b"d",b"def"):
            with patch.object(self.image,"read_plain",return_value=reply):
                with self.assertRaises(DynamicError):f.read(2)
            self.assertEqual(3,f.tell())
        self.assertEqual(b"de",f.read(2))
        self.assertEqual([(7,2)],self.calls)


class NativeTransport(unittest.TestCase):
    """Unbound survey, standalone reference, foreground job and cached batch."""

    @staticmethod
    def broken(error):
        image=object.__new__(ipsw.AEAImage)
        image._partitions=(0,1<<20)
        image.manifest={"device":"iPhone14,7"}
        def read(offset,n):
            raise error
        image.read_plain=read
        return image

    def test_native_reads_without_inventory_preserve_the_bounded_source_error(self):
        for action in ("index","reference","extract"):
            for why in ("timeout","changed","dropped","range","limit","busy"):
                image=self.broken(retry.FirmwareUnavailable(why))
                with self.subTest(action=action,why=why):
                    with self.assertRaises(retry.FirmwareUnavailable) as fault:
                        if action=="index":image.index()
                        elif action=="extract":image.extract_bundle("Sample.bundle",Path("not-written"))
                        else:image.reference_files("Sample.bundle")
                    self.assertEqual("source-"+why,fault.exception.public_code)
                    self.assertNotIn("pyfsapfs",str(fault.exception))

    def test_new_operation_on_same_image_has_its_own_status(self):
        image=self.broken(retry.ReadStopped("sensitive path"))
        with self.assertRaises(retry.ReadStopped) as stopped:
            image.index()
        self.assertNotIn("sensitive",str(stopped.exception))
        image.read_plain=self.broken(OSError("ordinary")).read_plain
        with self.assertRaises(OSError):
            image.index()
        image.read_plain=self.broken(retry.FirmwareUnavailable("limit")).read_plain
        with self.assertRaises(retry.FirmwareUnavailable) as fault:
            image.reference_files("Sample.bundle")
        self.assertEqual("limit",fault.exception.reason)

    def test_reference_error_is_not_bound_to_primary_inventory(self):
        with ipsw.catalog_attempt.inventory(URL) as first:
            self.assertIs(first,ipsw.catalog_attempt.bind(URL))
            image=self.broken(retry.FirmwareUnavailable("timeout"))
            with self.assertRaises(retry.FirmwareUnavailable):
                image.reference_files("Sample.bundle")
            first.check()
            self.assertIsNone(first.reason)

    def test_late_directory_error_and_false_success_at_read_boundary(self):
        image=self.broken(retry.FirmwareUnavailable("timeout"))
        def opened(status):
            stream=image.apfs_reader(status)
            class Directory:
                def get_number_of_sub_file_entries(self):
                    try:
                        stream.read(1024)
                    except retry.FirmwareUnavailable:
                        raise SystemError("directory count unavailable") from None
            return None,Directory()
        image.carrier_directory=opened
        with self.assertRaises(retry.FirmwareUnavailable) as fault:
            image.index()
        self.assertEqual("timeout",fault.exception.reason)
        def suppressed(bundle,destination,status):
            try:
                image.apfs_reader(status).read(32)
            except retry.FirmwareUnavailable:
                return {"a":b"false success"}
        image._copy_bundle=suppressed
        with self.assertRaises(retry.FirmwareUnavailable):
            image.reference_files("Sample.bundle")

    def test_interruption_of_real_batch_discards_reader_and_staging(self):
        import tempfile
        from gui_backend import BatchBundleFetcher
        target=dict(product="iPhone14,7",build="24C101",version="27.3.1",hardware="D27AP")
        for problem in (retry.ReadStopped("stop"),retry.FirmwareUnavailable("timeout")):
            batch=BatchBundleFetcher(target)
            batch.urls=(URL,)
            batch.url=URL
            batch.image=self.broken(problem)
            with self.subTest(problem=type(problem)),tempfile.TemporaryDirectory() as space:
                root=Path(space)/"extract"
                root.mkdir()
                with patch.object(ipsw,"staging_directory",return_value=root),self.assertRaises(type(problem)):
                    batch(device=target["product"],hardware=target["hardware"],build=target["build"],
                          version=target["version"],bundle="Sample.bundle",identifier="Sample")
                self.assertIsNone(batch.image)
                self.assertFalse(root.exists())


class ManualCatalog(unittest.TestCase):
    def setUp(self):
        self.notices=[]
        self.received=[]
        self.sent=[]
        self.answers=[]
        self.buffer=ipsw.partial_index.Session()
        self.addCleanup(self.buffer.clear)
        self.enterContext(patch.object(ipsw,"apple_open",self.get))
        self.enterContext(patch.object(retry,"_pause",return_value=None))
        self.enterContext(ipsw.observe_ranges(self.received.append))
        self.enterContext(retry.firmware_download(lambda:False,self.notices.append))

    def get(self,url,headers):
        self.sent.append((url,dict(headers)))
        answer=self.answers.pop(0)
        if isinstance(answer,Exception):raise answer
        return answer

    @contextmanager
    def manual(self,*,target=TARGET,url=URL):
        with self.buffer.request(target),ipsw.partial_index.primary(target) as part, \
                ipsw.catalog_attempt.inventory(url,part) as attempt,ipsw.RemoteRange(url) as read:
            read.seek(12)
            yield read,attempt
            attempt.finish_directory()

    def prime(self,*,probe=PUBLIC,payload=PUBLIC,tag=TAG,omit=()):
        self.answers=[Reply(tag=tag,add=probe),
                      Reply(b"abcd",start=12,size=4,tag=tag,add=payload,skip=omit),
                      TimeoutError(),TimeoutError(),TimeoutError()]
        with retry.firmware_download(lambda:False,self.notices.append), \
                self.assertRaises(retry.FirmwareUnavailable)as fault,self.manual()as (read,attempt):
            self.assertEqual(b"abcd",read.read(4))
            read.read(7)
        self.assertEqual("timeout",fault.exception.reason)
        self.assertEqual([],self.answers)
        self.sent.clear()
        self.received.clear()
        self.notices.clear()

    def fresh(self,total=1000,tag=TAG,probe=PUBLIC,**kwargs):
        self.answers=[Reply(tag=tag,total=total,add=probe),
                      Reply(b"wxyz",start=12,size=4,tag=tag,total=total,add=PUBLIC)]
        with self.manual(**kwargs)as (read,_):self.assertEqual(b"wxyz",read.read(4))
        self.assertEqual([4],self.received)
        self.assertIsNone(self.buffer.saved)

    def test_new_connection_required_and_no_double_count(self):
        self.prime()
        self.assertEqual(4,self.buffer.saved.size)
        self.answers=[Reply(add=PUBLIC),Reply(b"XY",start=16,size=2,add=PUBLIC)]
        with self.manual()as (read,_):
            self.assertEqual(b"abcdXY",read.read(4)+read.read(2))
            self.assertEqual((18,1,2,6),(read.tell(),read.requests,read.transferred,read._requested))
        self.assertEqual([2],self.received)
        self.assertEqual(["bytes=0-0","bytes=16-17"],[r["Range"] for _,r in self.sent])
        self.assertEqual(1,len(self.notices))
        self.assertNotIn(URL,self.notices[0])
        self.assertIsNone(self.buffer.saved)

    def test_no_reuse_across_resource_changes_or_expiry(self):
        for change in (dict(total=999),dict(tag='"other"'),dict(probe=()),dict(url=URL+'x'),
                       *(dict(target=TARGET[:i]+('Other',)+TARGET[i+1:]) for i in range(4))):
            with self.subTest(change=change):
                self.prime()
                self.fresh(**change)
        self.prime()
        self.buffer.saved.expires=0
        self.fresh()

    def test_denied_or_ambiguous_cacheability_drops_the_window(self):
        for hints in ((), (("Cache-Control","public,max-age=600,no-store"),),
                      (("Cache-Control","private,max-age=600"),),
                      (("Cache-Control","public,max-age=0"),), PUBLIC+PUBLIC,
                      PUBLIC+(("Vary","Origin"),), PUBLIC+(("Age","604801"),),
                      PUBLIC+(("Set-Cookie","foo"),),PUBLIC+(("Cache-Control","no-store"),)):
            for position in ("probe","payload"):
                with self.subTest(position=position,hints=hints):
                    self.prime(**{position:hints})
                    self.assertIsNone(self.buffer.saved)
        for tag in (None,'W/"etag"','""'):
            self.prime(tag=tag)
            self.assertIsNone(self.buffer.saved)
        self.prime(omit=("Content-Length",))
        self.assertIsNone(self.buffer.saved)

    def test_only_exact_previous_ranges_and_no_resume_during_assessment(self):
        self.prime()
        self.answers=[Reply(add=PUBLIC),Reply(b"ab",start=12,size=2,add=PUBLIC),
                      Reply(b"abcd",start=12,size=4,add=PUBLIC)]
        with self.manual()as (read,attempt):
            self.assertEqual(b"ab",read.read(2))
            attempt.finish_directory()
            read.seek(12)
            self.assertEqual(b"abcd",read.read(4))
        self.assertEqual([2,4],self.received)

    def test_reference_and_unbound_reads_do_not_use_the_buffer(self):
        self.prime()
        self.answers=[Reply(add=PUBLIC),Reply(b"abcd",start=12,size=4,add=PUBLIC)]
        with self.buffer.request(TARGET),ipsw.RemoteRange(URL) as stream:
            stream.seek(12)
            self.assertEqual(b"abcd",stream.read(4))
        self.assertEqual([4],self.received)
        self.assertIsNone(self.buffer.saved)

    def test_no_store_after_replay_forbids_retention(self):
        self.prime()
        self.answers=[Reply(add=PUBLIC),Reply(b"xy",start=16,size=2,add=(("Cache-Control","no-store"),))]
        with self.assertRaises(retry.FirmwareUnavailable),self.manual()as (read,_):
            self.assertEqual(b"abcdxy",read.read(4)+read.read(2))
            raise retry.FirmwareUnavailable("dropped")
        self.assertIsNone(self.buffer.saved)

    def test_transfer_limit_and_stop_also_apply_to_memory(self):
        self.prime()
        self.answers=[Reply(add=PUBLIC)]
        with self.assertRaisesRegex(DynamicError,"transfer budget"),self.manual()as (read,_):
            read._requested=ipsw.MAX_TRANSFER-3
            read.read(4)
        self.assertIsNone(self.buffer.saved)
        self.prime()
        self.answers=[Reply(add=PUBLIC)]
        with self.assertRaises(retry.ReadStopped),self.manual()as (read,_):
            with retry.firmware_download(lambda:True,self.notices.append):read.read(4)
        self.assertIsNone(self.buffer.saved)

    def test_no_retention_on_other_failures_and_new_segments_stay_network_reads(self):
        for problem in (ipsw.IntegrityError(),retry.ReadStopped(),OSError(),retry.FirmwareUnavailable("changed"),
                        retry.FirmwareUnavailable("range"),retry.FirmwareUnavailable("limit")):
            self.answers=[Reply(add=PUBLIC),Reply(b"abcd",start=12,size=4,add=PUBLIC),
                          Reply(b"abcd",start=12,size=4,add=PUBLIC)]
            with self.assertRaises(type(problem)),self.manual()as (read,_):
                read.read(4)
                read.seek(12)
                read.read(4)
                raise problem
            self.assertEqual([],self.answers)
            self.assertIsNone(self.buffer.saved)

    def test_caps_and_partial_reply(self):
        for bound,amount in (("MAX_BYTES",4),("MAX_PARTS",1)):
            self.answers=[Reply(add=PUBLIC),Reply(b"abcd",start=12,size=4,add=PUBLIC),
                          Reply(b"xy",start=16,size=2,add=PUBLIC)]
            with patch.object(ipsw.partial_index,bound,amount),self.assertRaises(retry.FirmwareUnavailable),self.manual()as (read,_):
                read.read(4)
                read.read(2)
                raise retry.FirmwareUnavailable("dropped")
            self.assertEqual({(12,4):b"abcd"},self.buffer.saved.parts)
            self.buffer.clear()
        self.answers=[Reply(add=PUBLIC),Reply(b"ab",start=12,size=4,add=PUBLIC),
                      TimeoutError(),TimeoutError()]
        with self.assertRaises(retry.FirmwareUnavailable),self.manual()as (read,_):read.read(4)
        self.assertIsNone(self.buffer.saved)

    def test_idle_cleanup_race_cannot_clear_a_newer_window(self):
        import threading
        self.prime()
        old=self.buffer._expiry
        self.assertTrue(old.daemon)
        self.buffer.clear()
        old.join(timeout=3)
        self.assertFalse(old.is_alive())
        self.prime()
        current=self.buffer.saved
        with patch.object(threading,"current_thread",return_value=old):
            old.function()
        self.assertIs(current,self.buffer.saved)
        with patch.object(threading,"current_thread",return_value=self.buffer._expiry):
            real=self.buffer._expiry
            real.function()
            real.cancel()
        real.join(timeout=3)
        self.assertIsNone(self.buffer.saved)

    def test_cleanup_thread_failure_preserves_cause_and_releases_memory(self):
        with patch.object(ipsw.partial_index.threading.Timer,"start",side_effect=RuntimeError("busy")):
            self.prime()
        self.assertIsNone(self.buffer.saved)
        self.assertIsNone(self.buffer._expiry)


class TransferProgress(unittest.TestCase):
    def test_intermediate_bytes_are_ephemeral(self):
        from cs_service import Request
        import cs_service
        for method,phase,initial in (("catalog","catalog","Читаем каталог Apple"),
                                     ("download","download","MobiCom_mn"),
                                     ("read","read","Ищем пакеты для SIM")):
            with self.subTest(method=method):
                frames=[]
                q=Request(1,method,None,frames.append)
                info=dict(key="a"*32,verified=1,failures=0) if method=="download" else {}
                clock=[0]
                def tick():
                    clock[0]+=2
                def stream(size,part):
                    return Stream(b"b"*size,start=24,size=size,total=100000,split=part,on_read=tick)
                get=[Reply(total=100000),stream(48*1024,1024),stream(1024,1024)]
                with patch.object(ipsw.time,"monotonic",lambda:clock[0]),patch.object(cs_service.core,"log") as log, \
                     patch.object(ipsw,"apple_open",side_effect=get),retry.firmware_download(q.stopped,q.log), \
                     ipsw.observe_ranges(q.received,q.fragment),\
                     ipsw.RemoteRange(URL) as r:
                    q.meter(phase,1,7,initial,force=True,**info)
                    r.seek(24)
                    self.assertEqual(len(r.read(49152)),49152)
                    r.seek(24)
                    self.assertEqual(len(r.read(1024)),1024)
                progress=[p for p in frames if p["type"]=="progress"]
                self.assertEqual([49152,50176],[p["bytes"] for p in progress if p["bytes"]])
                self.assertEqual([initial]*2,[p["label"] for p in progress[-2:]])
                self.assertEqual(0,log.call_count)
                self.assertFalse(any(p["type"]=="log" for p in frames))
                self.assertEqual(12,len(progress))
                self.assertIn("3 из 48",progress[1]["label"])
                self.assertIn("43 из 48",progress[-3]["label"])
                for p in progress:
                    self.assertEqual((phase,1,7),(p["phase"],p["done"],p["total"]))
                    self.assertNotIn(URL,str(p))
                    self.assertTrue(all(p[k]==v for k,v in info.items()))
                    self.assertTrue(p['label'].startswith(initial), p['label'])

    def test_retry_recovery_never_replaces_underlying_task(self):
        from cs_service import Request
        import cs_service
        for method in ("catalog","download","read"):
            frames=[]
            q=Request(1,method,None,frames.append)
            with self.subTest(method=method),patch.object(cs_service.core,"log"), \
                 patch.object(ipsw,"apple_open",side_effect=[Reply(),TimeoutError(),Reply(start=24)]), \
                 retry.firmware_download(q.stopped,q.log),patch.object(retry,"_pause"), \
                 ipsw.observe_ranges(q.received),ipsw.RemoteRange(URL) as r:
                q.meter(method,1,5,"Начало",force=True)
                r.seek(24)
                r.read(1)
                self.assertEqual((method,1,5,"Начало"),q.phase)
                progress=[p for p in frames if p["type"]=="progress"]
                self.assertEqual((method,"Начало",1),
                                 (progress[-1]["phase"],progress[-1]["label"],progress[-1]["bytes"]))
                self.assertEqual(2,len([p for p in frames if p["type"]=="log"]))

class PublicHints(unittest.TestCase):
    def test_partial_read_has_no_stale_comparison_or_invented_slot(self):
        from cs_snapshot import observe
        raw={'kOne': {'profile':'T', 'comparisonFiles': {'old':True}}}
        output=dict(lines=raw,ready=False)
        observe(output,[])
        self.assertEqual(output['lines'],{'kOne': {'profile':'T'}})
        self.assertIn('comparisonFiles',raw['kOne'])
        for bad in ([{}],None,{'kOne':[]},{0:{}}):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                observe(dict(lines=bad,ready=False),[])
        for empty in ([],{}):
            view=dict(lines=empty,ready=True)
            observe(view,[])
            self.assertEqual(view['lines'],{})

    def test_device_fallback_preserves_catalog_cause_in_text(self):
        from types import SimpleNamespace
        from carrier_cdn.integration import catalog_notice
        from carrier_cdn.errors import FirmwareUnavailable
        from cs_packages import device_view
        for kind,expected in FirmwareUnavailable.messages.items():
            with self.subTest(kind=kind):
                notice=catalog_notice(FirmwareUnavailable(kind))
                device=SimpleNamespace(rows=[],dynamic_rows=[])
                view=dict(device={},lines=[],rows=[],catalog_ready=False,warning=str(notice))
                output=device_view(device,view)
                self.assertFalse(output['ready'])
                self.assertEqual(output['lines'], {})
                self.assertTrue(output['warning'].endswith(expected),output['warning'])

    def test_catalog_wraps_safe_registered_error_without_its_traceback(self):
        from carrier_cdn.integration import catalog_notice
        from carrier_cdn.errors import FirmwareUnavailable, IntegrityError, source_problem
        for kind,expected in FirmwareUnavailable.messages.items():
            with self.subTest(kind=kind):
                try:
                    try:
                        raise FirmwareUnavailable(kind) from TimeoutError('secret')
                    except FirmwareUnavailable as failure:
                        raise DynamicError('wrapped secret') from failure
                except DynamicError as wrapper:
                    notice=catalog_notice(wrapper)
                    self.assertIsNone(notice.__context__)
                    self.assertIsNone(notice.__cause__)
                    self.assertIsNone(notice.__traceback__)
                    self.assertEqual(str(notice),expected)
                    self.assertIsInstance(notice,FirmwareUnavailable)
                    self.assertEqual(notice.public_code,'source-'+kind)
                    blocked=IntegrityError('digest mismatch')
                    blocked.__cause__=wrapper
                    self.assertIn('подлинности',source_problem(blocked))
                    self.assertNotEqual(source_problem(blocked),expected)
                    self.assertNotIn('secret',source_problem(expected+' secret'))
        loop=DynamicError('private')
        loop.__cause__=loop
        self.assertNotIn('private',str(catalog_notice(loop)))

    def test_worker_emits_only_registered_public_causes(self):
        import contextlib
        from unittest.mock import Mock
        import cs_service
        from carrier_cdn.errors import FirmwareUnavailable
        ws=Mock()
        ws.engine.callbacks.side_effect=lambda *args:contextlib.nullcontext()
        with patch.object(cs_service.core,"log"):
            for name in (*FirmwareUnavailable.messages,"private01234"):
                with self.subTest(name=name):
                    ws.execute.side_effect=FirmwareUnavailable(name)
                    result=cs_service.Request(7,"catalog",ws,Mock()).execute({})
                    self.assertFalse(result['success'])
                    self.assertEqual('source-'+(name if name in FirmwareUnavailable.messages else 'busy'),result['code'])
                    self.assertNotIn('private01234',str(result))
                    self.assertNotIn(URL,str(result))
                    nested=DynamicError(URL+' private01234')
                    nested.__cause__=ws.execute.side_effect
                    ws.execute.side_effect=nested
                    self.assertEqual(result,cs_service.Request(8,"catalog",ws,Mock()).execute({}))


    def test_slow_interrupted_unavailable_quota_and_history(self):
        from carrier_cdn.errors import source_problem
        from carrier_cdn.integration import catalog_notice
        from unittest.mock import Mock
        for error,phrase,attempts,history in (
                (TimeoutError("secret"),"не ответил вовремя",3,False),
                (ConnectionResetError("secret"),"прервалось",3,False),
                (HTTPError(URL,503,"secret",{},None),"временно недоступен",3,False),
                (HTTPError(URL,429,"secret",{"Retry-After":"120"},None),"ограничил",1,False),
                (TimeoutError("secret"),"raw.githubusercontent.com",3,True)):
            with self.subTest(phrase=phrase),retry.firmware_download(lambda:False,lambda msg:None),patch.object(retry,"_pause"):
                call=Mock(side_effect=error)
                with self.assertRaises(retry.FirmwareUnavailable) as caught:retry.read_firmware(call,history=history)
                self.assertEqual(attempts,call.call_count)
                public=source_problem(caught.exception)
                self.assertIn(phrase,public)
                self.assertNotIn("secret",public)
                self.assertNotIn(URL,public)
                self.assertEqual(public,str(catalog_notice(caught.exception)))
                self.assertEqual(public,source_problem(catalog_notice(caught.exception)) or public)

    def test_inconsistent_interval_and_expired_resource_stop_without_retry(self):
        from carrier_cdn.errors import source_problem
        for failure,phrase in (
                (Reply(start=5),"часть архива"),
                (Reply(start=4,tag='"new"'),"изменился"),
                (HTTPError(URL,412,"secret",{},None),"изменился")):
            with self.subTest(phrase=phrase),retry.firmware_download(lambda:False,lambda msg:None),patch.object(
                    ipsw,"apple_open",side_effect=[Reply(),failure]) as get:
                with ipsw.RemoteRange(URL) as stream:
                    stream.seek(4)
                    with self.assertRaises(retry.FirmwareUnavailable) as caught:stream.read(1)
                    self.assertIn(phrase,source_problem(caught.exception))
                    self.assertEqual((4,0,0),(stream.tell(),stream.requests,stream.transferred))
                self.assertEqual(2,get.call_count)
                self.assertTrue(failure.closed)


if __name__=="__main__":unittest.main()
