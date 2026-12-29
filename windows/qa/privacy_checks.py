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
    def test_long_archive_text_is_replaced_as_a_unit_without_touching_original(self):
        from privacy import journal_rows
        import privacy
        raw='FixtureOnlyVV'+' a b c d = '*30000+'the_end'
        text='г'*16384
        with tempfile.TemporaryDirectory() as base:
            archive=Path(base)/'log.jsonl'
            body='\n'.join(json.dumps(dict(message=m,event='error')) for m in ['Начало',raw,'Конец'])+'\n'
            archive.write_text(body,'utf-8')
            with patch.object(privacy,'export_text',wraps=privacy.export_text)as hide:
                rows=journal_rows(archive)
                checked=saved_tail(archive)
                self.assertEqual(len(rows),3)
                self.assertTrue(all(x['kind']=='error' for x in rows))
                self.assertEqual(rows[0]['text'],'Начало')
                self.assertEqual(rows[-1]['text'],'Конец')
                self.assertIn('длинн',rows[1]['text'])
                self.assertIn(rows[1]['text'],checked)
                archive.write_text(raw+'\n','utf-8')
                self.assertEqual(saved_tail(archive).strip(),rows[1]['text'])
                safe=clean_record({raw:raw,'message':raw,'ok':True})
                self.assertNotIn('FixtureOnlyVV',repr(safe)+str(rows)+checked)
                self.assertEqual(safe['message'],rows[1]['text'])
                self.assertTrue(safe['ok'])
                self.assertTrue(all(len(str(z.args[0]))<=16384 for z in hide.call_args_list))
                self.assertEqual(clean_record(text),text)
            self.assertEqual(archive.read_text(encoding='utf-8'),raw+'\n')

    def test_sanitized_device_and_environment_paths(self):
        roots=['%OneDrive%\\','%OneDriveCommercial%/','%HOMEDRIVE%%HOMEPATH%\\',
               '%homepath%/', '%userProfile%/', '$env:LOCALAPPDATA\\', '$env:USERPROFILE\\',
               '$HOME/', '$env:OneDrive/', '~/Documents/', '~\\Desktop\\',
               '/private/var/mobile/', '/var/mobile/', '/var/folders/', '/private/var/containers/',
               'C%3A%5CUsers%5C', 'd%3a%2fHome%2f', '%5c%5cfiles%5cdocs%5c',
               'file:/Users/test/', 'C:/Документы/', '\\\\?\\UNC\\server\\dir\\',
               '\\\\S\\Home\\', '%USERPROFILE%%5C', '%25USERPROFILE%25%5C']
        for index,root in enumerate(roots):
            for tail in ('CaseA2600', 'Работа · CaseA2600\\файл', 'Личные файлы/CaseA2600',
                         "O'Brien · CaseA2600.txt", 'O%27Brien%20CaseA2600%2eini'):
                with self.subTest(path=index,tail=tail):
                    raw='Папка «'+root+tail+'» · SIM 1 · USB'
                    safe=export_text(raw)
                    self.assertEqual(safe,'Папка «'+HIDDEN+'» · SIM 1 · USB')
                    self.assertEqual(export_text(safe),safe)
                    raw='Ошибка · '+root+tail+' · iPadOS 27.3 (24C69)'
                    self.assertEqual(export_text(raw),'Ошибка · '+HIDDEN+' · iPadOS 27.3 (24C69)')
        for label in ('Data\\Originals','Data/ProfileCache','Откройте Data\\Logs',
                      '.\\CarrierPrism.exe --offline', 'Пакеты 17/679 · осталось 98%'):
            self.assertEqual(export_text(label),label)

    def test_grouped_equipment_serial_and_national_numbers(self):
        for sep in (' ', '\u00a0', '/', '／', '\u202f', '‐', '\u2009', '_', '-'):
            for cap,number in (
                    ('', '+7 (900) 000/11/22'), ('', '8/900/000/22/11'), ('','29/000/11/22'),
                    ('', '+375/44/000/11/22'), ('','01/234567/890123/4'), ('','250/01/000/011/22/33/44'),
                    ('', '89/0123/4567/8901/2345/F'), ('', '89/1234/5678/9012/3456/7890/f'),
                    ('','89/0000/9999/0011/2277/3322/4488/7799/00'),
                    ('S/N ', 'AA/BB/CC/DD/EE/22'), ('Serial No ', 'X7/A12/B90/C4'),
                    ('Серийный номер ', 'MF/Zz/01/BB/CC'), ('UDID ','12345678/abcdefabcdefabcd')):
                with self.subTest(cap=cap, sep=sep, length=len(number)):
                    raw='USB · '+cap+number.replace('/',sep)+' · SIM 2 · iOS 27.3 (24C69)'
                    safe=export_text(raw)
                    self.assertEqual(safe,'USB · '+cap+HIDDEN+' · SIM 2 · iOS 27.3 (24C69)')
                    self.assertEqual(safe,export_text(safe))
        for sample in ['USB · 24.12.2026 10:52:30', '1/678 · 900 КБ', 'iPad13,11 · 24C69',
                       'Диапазон n78/79', '250/01', '5G/4G/3G', 'S/N · пока нет', 'Серийный номер не задан']:
            self.assertEqual(export_text(sample),sample)

    def test_incomplete_values_and_unusual_keys_in_driver_messages(self):
        from privacy import journal_rows
        keys=('i\u200bc\u200ccid','ＭＳＩＳＤＮ','phone.number','I M E I','sim.id','ICCID[1]',
              'IMEI (SIM 2)','unique-device-id-data','International_Mobile_Subscriber_Identity',
              'Serial Number','DeviceName','SSID','Authorization','token')
        marker='FixtureOnlyVV'
        values=('"Ann '+marker+'"',"'O\\'Neil "+marker+"'",'guest '+marker,'\\"'+marker+'\\"',
                '"'+marker,'\n'+marker,'{"id":["'+marker+'"]}','[{"id":"'+marker+'"}]',
                'Company · '+marker, '["a", {"text":"x · SIM 2 · '+marker+'"}]',
                "'O'Neil "+marker+"'",'"Quoted" additional '+marker,'{"name":"a"} '+marker,
                '"two \\"quoted\\" words '+marker+'"')
        with tempfile.TemporaryDirectory()as folder:
            log=Path(folder)/'archive.jsonl'
            lines=[]
            for key in keys:
                with self.subTest(key=key):
                    self.assertEqual(list(clean_record({key:{'name':marker}}).values()),[HIDDEN])
                    for join in (': ',' = ','\u00a0:\u00a0','：','＝'):
                        for value in values:
                            raw='USB · '+key+join+value+' · SIM 2 · iOS 27.3 (24C69)'
                            safe=export_text(raw)
                            self.assertNotIn(marker,safe)
                            self.assertIn(HIDDEN,safe)
                            self.assertTrue(safe.endswith(' · SIM 2 · iOS 27.3 (24C69)'),safe)
                            self.assertEqual(export_text(safe),safe)
                            lines.append(json.dumps(dict(event='error',message=raw)))
            for offset in range(0,len(lines),600):
                batch=lines[offset:offset+600]
                log.write_text('\n'.join(batch),'utf-8')
                rows=journal_rows(log)
                self.assertEqual(len(rows),len(batch))
                self.assertNotIn(marker,str(rows))
                self.assertNotIn(marker,saved_tail(log))
        for public in ('iOS 27.3 (24C69)', '12:00:54 · 14 из 15', 'has_iccid=true',
                       'has_imsi=0 · LTE', 'CFBundleIdentifier=com.apple.Tele2_ru', 'Режим модема: доступен'):
            self.assertEqual(export_text(public),public)

    def test_driver_auth_and_profile_activations_stay_out_of_records(self):
        sample='FixtureOnlyVV'
        fields=('ActivationCode','SMDPAddress','MatchingID','eSIM_Activation_Code',
                'SM-DP+ Address','ЕID','AuthToken','ClientSecret','UDID2','subscriberNumber',
                'SIM Identifier','номер SIM-карты','UDID устройства','secretKey','_auth',
                'credentials','SessionID','SessionToken','session_id','cookie','Set-Cookie',
                'x-api-key','nonce','sim-identifier','EID 2','eSIM Confirmation Code',
                'activation_code','IMEI_1','IMSI2','Пароль','код активации')
        with tempfile.TemporaryDirectory() as folder:
            log=Path(folder)/'archive.jsonl'
            for key in fields:
                text='Ошибка USB · '+key+'='+sample+' · SIM 2 · iOS 27.3 (24C69)'
                doc={'message':text,'event':'error','extra':[{key:{'part':sample}}]}
                raw=json.dumps(doc,ensure_ascii=False)
                log.write_text(raw+'\n','utf-8')
                with self.subTest(key=key):
                    self.assertNotIn(sample,export_text(text))
                    self.assertNotIn(sample,saved_tail(log))
                    self.assertEqual(clean_record(doc)['extra'][0][key],HIDDEN)
                    with patch.object(op.core,'log_path',return_value=log):
                        result=op.safe_log()[0]['text']
                    self.assertNotIn(sample,result)
                    self.assertIn('Ошибка USB',result)
                    self.assertIn('iOS 27.3',result)
                    self.assertEqual(json.dumps(doc,ensure_ascii=False),raw)
        self.assertNotIn(sample,export_text('Authorization: Digest username="public", nonce='+sample))
        self.assertEqual(clean_record({'has_esim':True,'activation_required':False}),
                         {'has_esim':True,'activation_required':False})

    def test_bare_credentials_in_nested_errors_are_hidden_without_destroying_the_error(self):
        dummy = "Ex9mPle" * 6
        examples = [prefix + dummy for prefix in ("ghp_", "github_pat_", "sk-proj-", "xoxb-",
                    "Basic ", "Bearer ", "bEARer\t", "eyJkeyvalue.eyJbodyvalue.",
                    "LPA:1$activation.invalid$", "lpa:1$test.invalid$match$id$")]
        for i, secret in enumerate(examples):
            with self.subTest(case=i):
                text = "Загрузка прервана · " + secret + " · SIM 2 · 2 из 14"
                raw = {"call": [{"details": {"cause": text}}], "status": "io"}
                safe = clean_record(raw)["call"][0]["details"]["cause"]
                self.assertEqual(safe, "Загрузка прервана · " + HIDDEN + " · SIM 2 · 2 из 14")
                self.assertEqual(export_text(safe), safe)
                self.assertIn(dummy, raw["call"][0]["details"]["cause"])
                with tempfile.TemporaryDirectory() as folder:
                    f = Path(folder) / "data.jsonl"
                    f.write_text(json.dumps({"time":"12:30:45", "event":"error", "message":text}) + "\n", "utf-8")
                    exported = saved_tail(f)
                    self.assertNotIn(dummy, exported)
                    self.assertEqual(json.loads(exported)["message"], safe)
        for label in ("Basic", "Carrier · поддержка eSIM", "LPA: нет данных", "ask-profile-available",
                      "SIM 1 · раздел Basic · коды LTE", "MobiCom_mn 74.5.1 · iOS 27.4 beta 1 (24D5036l)"):
            self.assertEqual(export_text(label), label)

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
                    self.assertNotRegex(value,r'пункт\w*\s+[347]|не вводите INSTALL')
                    self.assertIn('F5',value)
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
        self.assertIn('F5',c._send_failure_message(True,'ошибка'))
        self.assertIn('каждую SIM',after)
        self.assertNotIn('iPhone',after)
        self.assertNotIn('Сбросить привязку',after)
        self.assertIn('повторно',after.lower())

    def test_device_messages_do_not_route_through_a_terminal_menu(self):
        import ast,inspect
        import cs_operations as op
        from gui_polish import display_text
        from gui_backend import gui_message
        for function in (op.core.execute_reset,op.core.execute_plan,op.core.choice_warnings,
                         op.core._binding_steps,op.core._send_failure_message):
            source=ast.parse(inspect.getsource(function))
            for node in ast.walk(source):
                if isinstance(node,ast.Constant) and isinstance(node.value,str):
                    self.assertNotRegex(node.value,r'(?i)пункт\w*\s+[347]\b|ответьте Q|не вводите INSTALL')
        for product in ('iPad13,2','iPhone18,1',''):
            raw=op.core._binding_steps(dict(product=product))
            self.assertEqual(raw,display_text(gui_message(raw)))
            self.assertIn('каждую SIM',raw)
            self.assertIn('ограничение',raw.lower())
            self.assertEqual('Восстановление' in raw,product.startswith('iPhone'))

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
