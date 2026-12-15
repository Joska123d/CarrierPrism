"""Separate, test-only process. Real iPhone APIs are replaced before accepting any commands."""
import os,sys
from pathlib import Path
from unittest.mock import patch
ROOT=Path(__file__).resolve().parents[1]
folder=Path(os.environ['LOCALAPPDATA']).resolve()
assert folder.is_relative_to(ROOT/'tmp') and os.environ['USBMUXD_SOCKET_ADDRESS']=='127.0.0.1:0'
sys.path.insert(0,str(ROOT.parent/'dev'))
os.environ['CS_SOURCE']='build/forum801/source'
from phone import setup
from carrier_cdn import integration
import carrier_app as core
sys.path.insert(0,str(ROOT/'engine'))
import cs_operations as op
from cs_service import run
from contextlib import redirect_stdout
def main():
    cache=ROOT/'tmp'/os.environ.get('CS_FIXTURE','virtual2')/'fs/cdn'
    assert cache.resolve().is_relative_to(ROOT/'tmp')
    wire=sys.stdout
    sys.stdout=sys.stderr
    with setup() as b:
        os.environ.update(CARRIER_CDN_DISABLE='0',CARRIER_CDN_OFFLINE='1',CARRIER_CDN_BUNDLE_ROOT='',
                          CARRIER_CDN_INDEX_ROOT=str(cache/'indexes'),CARRIER_CDN_CACHE_ROOT=str(cache))
        integration.reset_provider()
        core.bundle_settings.cache_clear()
        provider=integration.provider()
        assert provider.offline and provider.index_root==cache/'indexes'
        with patch.object(op,'read_usb_ids',return_value=(b.phone.udid,)):
            sys.argv=['virtual','device']
            sys.stdout=wire
            run()
            sys.stdout=sys.stderr
            print('QA virtual',b.phone.restarts,len(b.phone.sent_selectors))
if __name__=='__main__':main()
