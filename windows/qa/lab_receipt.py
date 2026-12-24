"""Never accept a desktop test that only exited without an assertion error."""
import tempfile
from pathlib import Path
import unittest

from desktop import require_result


class DesktopResult(unittest.TestCase):
    def setUp(self):
        self.home = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.file = self.home / 'lab.log'

    def test_completed(self):
        for newline in ('\n', '\r\n'):
            self.file.write_bytes(newline.join(
                ('START filtertoggle', 'OK press', 'PASS filtertoggle', '')).encode('utf-8-sig'))
            require_result(self.home, 'filtertoggle')

    def test_no_result(self):
        with self.assertRaises(FileNotFoundError):
            require_result(self.home, 'screens')
        start, end = 'START screens', 'PASS screens'
        for rows in ([], [start], [end], [end, start], [start, start, end], [start, end, end],
                     [start, end, 'Unhandled failure'], [start, 'Dispatcher error X', end],
                     [start, 'PASS keyboard'], [start, 'PASS screens extra'], [start, end, 'late']):
            self.file.write_bytes(('\n'.join(rows)+'\n').encode())
            with self.subTest(rows=rows), self.assertRaises(RuntimeError):
                require_result(self.home, 'screens')


if __name__ == '__main__':
    unittest.main()
