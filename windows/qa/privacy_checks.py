"""Synthetic diagnostics only. No local user history and no device access."""
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
from privacy import HIDDEN,clean_record,export_text,saved_tail
import cs_operations as op

class PrivateFields(unittest.TestCase):
    def test_ui_actions_match_the_actual_windows_client(self):
        from gui_backend import gui_message
        from datetime import datetime, timezone
        raw = 'Пункт 4, пункт 3, пунктом 7, пункта 3 (2026-01-31 23:59 UTC)'
        text = gui_message(raw)
        self.assertIn('F5', text)
        self.assertIn('Сбросить привязку', text)
        self.assertIn('Вернуть исходный профиль', text)
        self.assertNotIn('пункт', text.lower())
        self.assertIn(datetime(2026,1,31,23,59,tzinfo=timezone.utc).astimezone().strftime('%d.%m.%Y %H:%M'),text)
        self.assertEqual(gui_message(text),text)
        self.assertEqual(gui_message('2026-17-35 42:65 UTC'),'2026-17-35 42:65 UTC')
        self.assertEqual(gui_message('Введите RETRY (или Q)'), 'Введите RETRY (или Q)')

    def test_grouped_numbers_and_serial_labels(self):
        for kind,number in (
            ('IMEI2','00 111111 222222 3'), ('ICCID','89 0100 0000 0000 0000 3'),
            ('EID','8900 0000 0000 0000 0000 0000 0000 0011'),
            ('IMSI','001-01-0000000001'),('MEID','A100 0000 1234 56'),
            ('MSISDN','001 100 000 332'),('SIM ID','0001 5555 9191'),
            ('Номер телефона','+7 (000) 555-00-11'),('IMEI 1','00 111111 222222 3'),
            ('S/N','ABC123TEST'),('SN','Q012345XYZ'),('SerialNumber','ABC0000001'),('Serial Number','ABC0000001'),
            ('DeviceName','"Test user’s iPhone"'),('UDID','00000000-0000000000000001')):
            with self.subTest(kind=kind):
                line=f'{kind}: {number} · iOS 27.3 (24C69)'
                self.assertEqual(export_text(line),f'{kind}: {HIDDEN} · iOS 27.3 (24C69)')
                self.assertEqual(export_text(export_text(line)),export_text(line))
        for value in ('IMEI: 12\u200b3456\u200b789000\u200b123','ICCID = 89 0111 2233 4455 6677 8'):
            self.assertTrue(export_text(value).endswith(HIDDEN))
    def test_grouped_fields_without_punctuation_and_unicode_spacing(self):
        for label,number in (
            ('IMSI ', '001 00 0112223334'),('IMEI ', '00 111111 222222 3'),('EID ', '8900 0000 0000 0000 0000 0000 0000 0011'),
            ('S/N ', 'Q012345XYZ'),('Телефон: ', '+7\u202f(000)\u202f555-00-11'),
            ('Номер телефона: ', '8\u00a0000\u202f555\u201100\u201111'),
            ('Phone Number: ','+1\u2009000\u2009555\u20090011'),
            ('MSISDN ', '+7\u200b000\u200b555\u200b0011')):
            with self.subTest(label=label):
                self.assertEqual(export_text(label+number+' · USB'),label+HIDDEN+' · USB')

    def test_escaped_unicode_does_not_break_other_events(self):
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            events=['Начало', 'ошибка \ud800', 'строка\u2028продолжение', 'текст\x85дальше', 'Конец']
            for ascii_only in (True,False):
                raw='\n'.join(json.dumps({'message':s},ensure_ascii=ascii_only or i==1) for i,s in enumerate(events))
                log.write_text(raw+'\n','utf-8')
                with patch.object(op.core,'log_path',return_value=log):
                    archive=op.safe_log()
                json.dumps(archive,ensure_ascii=False).encode('utf-8')
                self.assertEqual([x['text'] for x in archive],[s.replace('\ud800','\ufffd') for s in events])

    def test_more_identifiers_in_an_archived_message(self):
        for sample in ('900 001-23-45','900‑001‑23‑45','89 0101 0000 0000 0000 3',
                       '+375 (29) 111-22-33','02:be:ee:09:10:b0','02-BE-EE-09-10-B0',
                       'test.guest+name@example.test','A1B2C3D4E5F6A1B2C3D4E5F6A1B2C3D4'):
            with self.subTest(sample=sample):
                self.assertEqual(export_text('USB · '+sample+' · iOS 27.3 (24C69)'),
                                 'USB · '+HIDDEN+' · iOS 27.3 (24C69)')
        for label in ('ICCID2','EID 1','Apple ID','DeviceID','WiFi SSID','E-mail'):
            with self.subTest(key=label):
                self.assertEqual(clean_record({label:'private'}),{label:HIDDEN})
                self.assertEqual(export_text(label+': secret-value'),label+': '+HIDDEN)

    def test_archive_time_must_be_only_a_timestamp(self):
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            values=['2026-12-19T13:15:12+00:00','2026-12-19T13:15:12Z','13:15:12',
                    'private-test','2026-12-19T13:15:12Z\nprivate-test',{'name':'sensitive'},None]
            log.write_text('\n'.join(json.dumps(dict(time=v,message='USB')) for v in values),'utf-8')
            with patch.object(op.core,'log_path',return_value=log):
                self.assertEqual([x['time'] for x in op.safe_log()],values[:3]+['']*4)

    def test_known_safe_information_stays_readable(self):
        for label in ('SIM 1 · Телефон подключён','MTN_cy 74.5.1 · iOS 27.4 beta 1 (24D5036h)',
                      '2026-12-19 15:10:22 · SIM 2 · 2 из 679','Cеть 250 20','850 МБ · 15 ошибок'):
            self.assertEqual(export_text(label),label)
    def test_secrets_and_multiple_fields(self):
        value=export_text('IMEI = 00 111111 222222 3, ICCID: 89 0100 0000 0000 0000 3, Token: Bearer abc.xyz')
        self.assertEqual(value,f'IMEI = {HIDDEN}, ICCID: {HIDDEN}, Token: {HIDDEN}')
        self.assertNotIn('GuestName',export_text(r'C:\Users\GuestName\AppData\Local'))
        record=clean_record({'IMEI 2':'incoming','serial_no':'test','meID':'test','S/N':'test','eID':'test','SN':'test'})
        self.assertEqual(set(record.values()),{HIDDEN})
    def test_json_is_still_valid_and_an_error_is_not_lost(self):
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            row={'time':'2026-12-19T15:00:00','event':'gui_error','error':'Нет сети · IMEI: 00 111111 222222 3',
                 'UDID':'DO-NOT-EXPORT','info':{'IMSI':'000 11 22222 44444','name':'Public'}}
            log.write_text(json.dumps(row,ensure_ascii=False)+'\n','utf-8')
            data=saved_tail(log)
            self.assertNotIn('DO-NOT-EXPORT',data)
            self.assertEqual(json.loads(data)['UDID'],HIDDEN)
            with patch.object(op.core,'log_path',return_value=log):
                self.assertEqual(op.safe_log(),[dict(time=row['time'],text='Нет сети · IMEI: '+HIDDEN,kind='error')])
    def test_incomplete_json_never_becomes_a_public_diagnostic(self):
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            log.write_text('{"message":"hidden partial value\n'+'[{"password":"hidden partial\n','utf-8')
            self.assertNotIn('hidden partial',saved_tail(log))

if __name__=='__main__':unittest.main(verbosity=2)
