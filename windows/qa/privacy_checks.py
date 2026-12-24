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
    def test_projected_archive_only_touches_display_messages(self):
        import privacy
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            line=json.dumps({'message':r'USB C:\Users\Private\private-path','event':'hidden_error',
                             'time':'12:00:02','context':{'extra':'private-context'}})
            log.write_text((line+'\n')*901+('{"event":"private-event"}\n'*28),'utf-8')
            with patch.object(privacy,'export_text',wraps=privacy.export_text) as mask:
                data=privacy.journal_rows(log)
            self.assertEqual(len(data),900)
            self.assertEqual(mask.call_count,900)
            self.assertTrue(all(x==dict(text='USB '+HIDDEN,time='12:00:02',kind='error') for x in data))
            self.assertNotIn('private-',str(data))

    def test_public_firmware_and_package_labels_are_not_numbers(self):
        source=ROOT/'app'/'Assets'
        builds=json.loads((source/'Builds.json').read_text('utf-8-sig'))
        examples=json.loads((source/'GuideExamples.json').read_text('utf-8-sig'))
        for product,releases in builds.items():
            for entry in releases:
                text=f"{product} · {entry['label']} ({entry['build']})"
                self.assertEqual(export_text(text),text)
        for catalog in examples['snapshots']:
            for package in catalog['files']:
                text=f"Профиль {package['name']} {package['version']} · {catalog['title']}"
                self.assertEqual(export_text(text),text)

    def test_mobile_numbers_without_field_caption(self):
        samples=[prefix+code+' 000-11-22' for prefix in ('','0','375 ','+375 ','8 0','80')
                 for code in ('25','29','33','44')]
        samples+=['8\u200e900\u2067000\u206911\u221222','+7 (900) 000\u00ad11\u00ad22',
                  '900 000\u200f11\u200f22','＋３７５ ２９ ０００－１１－２２',
                  '７（９００）０００－１１－２２','٨ ٩٠٠ ٠٠٠ ١١ ٢٢','＋7 900 000-11-22']
        for sample in samples:
            with self.subTest(sample=sample):
                result=export_text('SIM 2 · '+sample+' · iPadOS 27.3 (24C69)')
                self.assertEqual(result,'SIM 2 · '+HIDDEN+' · iPadOS 27.3 (24C69)')
                self.assertEqual(export_text(result),result)
        for label in ('Запрос 25 из 679','250 20','257 01','27.4 beta 1 (24D5036h)',
                      '2026-12-19 12:45:56','73.0 · 74.5.1','LTE 1800 · NR 3500','Сохранено 44 из 680'):
            self.assertEqual(export_text(label),label)

    def test_nonstandard_roots_and_query_values(self):
        private=["C:\\Users\\GuestName\\Documents\\PrivateProject\\a.txt",
                 "D:/Архив с пробелами/PrivateProject/Сводка.txt",
                 r"\\?\D:\Проекты\PrivateProject\Данные",r"\\example.invalid\PrivateProject\Данные",
                 "//example.invalid/PrivateProject/path",r"\\?\UNC\example.invalid\folder\PrivateProject",
                 r"C:\Users\O'Brien\PrivateProject\Данные","/Users/GuestName/PrivateProject",
                 "file:///C:/Users/GuestName/PrivateProject","/home/name/PrivateProject",
                 r"C:\123456789012345\PrivateProject\file",r"%USERPROFILE%\Documents\PrivateProject",
                 "https://example.invalid/a?value=PrivateProject&v=1",
                 "https://name:password@example.invalid/PrivateProject/test?token=sample"]
        for path in private:
            with self.subTest(case=private.index(path)):
                text='Ошибка чтения «'+path+'» · iOS 27.3 (24C69)\nUSB'
                safe=export_text(text)
                self.assertIn(HIDDEN,safe)
                self.assertTrue(safe.endswith('· iOS 27.3 (24C69)\nUSB'))
                self.assertTrue(safe.startswith('Ошибка чтения'))
                for forbidden in ('PrivateProject','GuestName','example.invalid','password','sample'):
                    self.assertNotIn(forbidden,safe)
                self.assertEqual(export_text(safe),safe)
                self.assertEqual(clean_record({'message':text})['message'],safe)
        for public in (r'Архив в Data\Originals',r'.\CarrierPrism.exe --offline',
                       'iPhone 17 Pro · 27.4 beta 1 (24D5036h)','12:30:45 · MTN_cy · 250 20'):
            self.assertEqual(export_text(public),public)

    def test_device_provider_names_and_grouped_slots(self):
        names=['InternationalMobileSubscriberIdentity','IntegratedCircuitCardIdentity',
               'IntegratedCircuitCardIdentifier','InternationalMobileEquipmentIdentity',
               'InternationalMobileEquipmentIdentity2','MobileEquipmentIdentifier',
               'EmbeddedIdentityDocument','MobileSubscriberIdentity','SubscriberID',
               'DeviceSerialNumber','MLBSerialNumber','UniqueDeviceIDData',
               'WiFiMACAddress','BasebandSerialNumber','SIMCardIdentifier',
               'MobilePhoneNumber','CarrierUserPhoneNumber','SIMPhoneNumber']
        for key in names:
            with self.subTest(key=key):
                self.assertEqual(clean_record({key:{'name':'private'}}),{key:HIDDEN})
                self.assertEqual(export_text(key+' = Sample-Number · LTE'),key+' = '+HIDDEN+' · LTE')
        for key in names[:6]:
            with self.subTest(long_name=key):
                self.assertEqual(export_text(key+': 01 2323 4567 6789 100 · USB'),
                                 key+': '+HIDDEN+' · USB')
        for key in ('International_Mobile_Subscriber_Identity',' SIM.Card.Identifier ',
                    'unique-device-id-data','i\u200bc\u200ccid','ＭＳＩＳＤＮ',
                    'IMEI\u00a02','мобильный номер','номер телефона','серийный номер'):
            with self.subTest(collapsed=key):
                self.assertEqual(list(clean_record({key:'sensitive'}).values()),[HIDDEN])
        labels={'has_imsi':True,'has_iccid':False,'mcc':'250','mnc':'20',
                'CFBundleIdentifier':'com.apple.Tele2_ru','build':'24C69','slot':'kOne'}
        self.assertEqual(clean_record(labels),labels)

    def test_exact_record_boundary_bom_and_truncated_utf8(self):
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            first='{"message":"Первое"}\r\n'.encode()
            last='{"message":"Последнее"}\r\n'.encode()
            log.write_bytes(b'\xef\xbb\xbf'+first+last)
            self.assertIn('Последнее',saved_tail(log,len(last)))
            self.assertNotIn('Первое',saved_tail(log,len(first)+len(last)-1))
            self.assertNotIn('Последнее',saved_tail(log,len(last)-1))
            self.assertNotIn('Последнее',saved_tail(log,0))
            with patch.object(op.core,'log_path',return_value=log):
                self.assertEqual([x['text'] for x in op.safe_log()],['Первое','Последнее'])

    def test_only_plain_message_cells_and_unambiguous_json(self):
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            log.write_text('\n'.join(['{"message":"ok"}',
                '{"message":"a","message":"private-duplicate"}',
                '{"message":{"text":"private-nested"}}',
                '{"error":["private-list"]}',
                '{"message":"private-nan","duration":NaN}',
                '{"message":"private-infinity","duration":1e550}',
                '{"message":12,"error":"Ошибка диска"}','{"message":"ok2"}']),'utf-8')
            with patch.object(op.core,'log_path',return_value=log):
                result=op.safe_log()
            self.assertEqual([x['text'] for x in result],['ok','Ошибка диска','ok2'])
            self.assertEqual(result[1]['kind'],'error')

    def test_bad_rows_do_not_evict_recent_archive_events(self):
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            log.write_text('\n'.join(json.dumps(dict(message='USB '+str(i))) for i in range(906))+
                           '\n'+('{"message":\n'*920),'utf-8')
            with patch.object(op.core,'log_path',return_value=log):
                rows=op.safe_log()
            self.assertEqual(len(rows),900)
            self.assertEqual((rows[0]['text'],rows[-1]['text']),('USB 6','USB 905'))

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

    def test_unconfirmed_write_and_downgrade_point_to_available_actions(self):
        from gui_backend import gui_message
        c=op.core
        identity=dict(bundle_identifier='com.apple.AA_xy',bundle_version='74.0')
        for product in ('iPhone18,1','iPad13,2',''):
            state=dict(identity,product=product,slot='kOne')
            info=dict(live=identity,identity=identity,matches_live=True)
            raw=[c.unresolved_attempt_message(state,'BB_xy 68.0',dict(reason=r,identity=identity))
                 for r in ['install-started','reset-started']]
            raw.append(c._unverifiable_binding_message(state,'BB_xy 68.0'))
            with patch.object(c,'load_baseline',return_value=identity):
                raw.append(c._downgrade_message(state,info,'BB_xy 68.0'))
            raw.append(c._downgrade_message(state,dict(info,matches_live=False),'BB_xy 68.0'))
            with patch.object(c,'load_baseline',return_value=dict(identity,bundle_identifier='com.apple.CC_xy')):
                raw.append(c._downgrade_message(state,info,'BB_xy 68.0'))
                with patch.object(c,'binding_verdict',return_value=('unknown',{})),self.assertRaises(c.BuildError) as old:
                    c.refuse_downgrade_over_own_package(state,'com.apple.BB_xy','68.0','BB_xy 68.0')
                raw.append(str(old.exception))
            for idx,value in enumerate(raw):
                with self.subTest(product=product,index=idx):
                    text=gui_message(value)
                    self.assertIn('SIM 1',text)
                    self.assertIn('F5',text)
                    self.assertIn('Профили',text)
                    self.assertNotRegex(text,r'пункт\w*\s+[347]|безопасен|верните исходный профиль|RETRY')
                    self.assertEqual('Сбросить привязку' in text,product.startswith('iPhone'))
                    if product.startswith('iPad'):self.assertIn('iPad',text)
                    if idx<2:self.assertNotIn('Телефон не изменён',text)
                    self.assertEqual(text,gui_message(text))
        after=gui_message(c._send_failure_message(True,'данные не записаны'))
        self.assertNotIn('iPhone',after)
        self.assertNotIn('Сбросить привязку',after)
        self.assertIn('повторно',after.lower())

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
