"""Initialize the original native library directory from a private worker process."""
import sys,os
def run():
    archive=next(p for p in sys.path if p.endswith('Adapter.zip'))
    # The host supplies both paths before importing any application code.
    # No current directory or user-writable Data directory is on sys.path.
    sys._MEIPASS=sys.prefix
    sys._carrier_home=sys.argv.pop()
    if not os.path.isabs(sys._carrier_home) or not os.path.isabs(sys._MEIPASS):
        raise RuntimeError('No portable storage')
    sys._pyinstaller_pyz=archive+'?41'
    sys.frozen=True
    sys.dont_write_bytecode=True
    dll_dir=os.add_dll_directory(sys._MEIPASS)
    import pyiboot01_bootstrap
    import cs_service
    cs_service.run()
