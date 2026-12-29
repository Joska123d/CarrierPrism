"""Provenance is advisory. It must not change any approved capability."""
from pathlib import Path
import json
import os
import plistlib
import stat
import sys
import unittest
from unittest.mock import patch
from types import SimpleNamespace

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ['USBMUXD_SOCKET_ADDRESS']='127.0.0.1:0'
os.environ['CARRIER_CDN_OFFLINE']='1'

from profile_info import _FIELD_KEYS, describe, profile_details, field_basis
from carrier_semantics import board_parameters
from carrier_cdn import catalog_facts
from carrier_cdn.download_retry import ReadStopped
from cs_packages import display


class OriginNotes(unittest.TestCase):
    def trace(self,base,extra=None):
        data={'carrier.plist':plistlib.dumps(base)}
        if extra is not None:
            data['overrides_d27_V53.plist']=plistlib.dumps(extra)
        picked,evidence=profile_details(data,'v53','iPhone18,1')
        self.assertEqual(picked,board_parameters(data,'V53AP'))
        code,where,signal,*names=evidence['fieldBasis'].split('|')
        self.assertEqual((code,len(where),len(names)),('1',31,3))
        return where,set(signal.split(',')),names,dict(describe(picked))

    def test_scoped_profile_notes_never_change_feature_values(self):
        values={'RCS':{'EnableRCSByDefault':False,'ShowRCSSwitch':True,'SupportsE2EE':False,
                       'ProvisioningData':{'ServerURL':'private.invalid'}},
                'MaxBluetoothModemConnections':[5], 'TetheringPhoneNumber':'private-number',
                'TetheringURL':'private-address','SMSSizeInBytesSentAsMMSInstead':640,
                'AllowAttachAPNEditing':True,'DataIndicatorOverrideForNRMmwave':'NRCA',
                'CarrierEntitlements':{'SupportedActions':['transferSIMService','private-item'],
                    'SupportPhysicalSIMtoESIMTransfer':False,'SupportsOnDevicePhysicalSIMConvert':True,
                    'SupportCrossPlatformSIMTransfer':True},
                'IMSConfig':{'Signaling':{'InviteErrorResponsesToTriggerCSFB':'-380, 3xx,403,503',
                    'RegistrationExpirationSeconds':'7200','DropRegistrationOnAirplaneModeToggle':False,
                    'UssdResponseTimeoutMilliseconds':20000},
                    'ConferenceCalling':{'ConferenceWaitForHoldTimeoutMilliseconds':'15000'}},
                'com.apple.voicemail.imap':{'MaxGreetingDuration':60},
                'fallback-apns':[{'configuration':[{'apn':'private-apn','type-mask':1}]}]}
        old=plistlib.dumps(values)
        observed_before=list(describe(values))
        result=field_basis(values,[])
        self.assertEqual(len(result.split('|')),9)
        self.assertTrue(result.endswith('|||'+'A'+
            '0100111---'+'0---------'+'----------'+'111---11-'+'.l5.640.s7200.20000.s15000.60.2.-380,3XX,403,503'))
        self.assertNotIn('private',result)
        self.assertEqual(old,plistlib.dumps(values))
        self.assertEqual(observed_before,list(describe(values)))
        pair={'apns':[{'apn':'web','type-mask':17,'AllowedProtocolMask':3}],
              'MVNOOverrides':{'item':{'SupportedSIMs':['private'],'OverrideConfiguration':{'Show5GSwitch':True}}}}
        base=field_basis(pair,[])
        self.assertEqual(len(base.split('|')),8)
        self.assertTrue(field_basis({**pair,'MaxBluetoothModemConnections':5},[]).startswith(base+'|A'))
        self.assertTrue(field_basis({'MaxBluetoothModemConnections':0},[]).endswith('.n0.......'))

    def test_network_note_bounds_and_strict_types(self):
        for invalid in [True,'5',5.0,-1,256,[True],[5,6],[],['5'],{'max':5}]:
            self.assertEqual(len(field_basis({'MaxBluetoothModemConnections':invalid},[]).split('|')),6)
        for invalid in [False,'false',{},['s'],0,999,1.0]:
            data={'RCS':{'ShowRCSSwitch':invalid},'AllowAttachAPNEditing':invalid}
            encoded=field_basis(data,[]).split('|')
            if type(invalid) is bool:self.assertEqual(encoded[8][2],'0')
            else:self.assertEqual(len(encoded),6)
        for field in [None,True,0,'','  ',' +\n ','secret'*512,{'unexpected':1}]:
            result=field_basis({'TetheringPhoneNumber':field,'VoLTECustomerCareWebsite':field},[])
            self.assertEqual(len(result.split('|')),6)
        for val in [True,3.0,'+2','-1',' 123','2\n','٠١','007','86401','s2500',1000000,'9'*3000]:
            self.assertEqual(len(field_basis({'IMSConfig':{'Signaling':{'RegistrationExpirationSeconds':val}}},[]).split('|')),6)
        for raw in ['x', '500,', 'abc.invalid', '0XX', '100', '3021', '12345678901',
                    '500,+403', '5XX,secret', '5XX,\n380', '5XX,X00', '4xx.' , '4XX,5XX|', '4XX,'*48+'4XX', True]:
            report=field_basis({'IMSConfig':{'Signaling':{'InviteErrorResponsesToTriggerCSFB':raw}}},[])
            self.assertEqual(len(report.split('|')),6)
        for raw,label in [('', 'e'),('3XX,4XXX,5XX,6XX','3XX,4XXX,5XX,6XX')]:
            report=field_basis({'IMSConfig':{'Signaling':{'InviteErrorResponsesToTriggerCSFB':raw}}},[])
            self.assertTrue(report.endswith('.'+label))

    def test_optional_details_yield_to_policy_and_existing_budget(self):
        data={'MaxBluetoothModemConnections':5,'Show5GSwitch':True,'AllowAttachAPNEditing':False}
        basic=field_basis({'Show5GSwitch':True},[])
        for n in (1,1130,1150,1159,1171,1200):
            with patch('profile_info._network_masks',return_value='r'*n):
                expected=field_basis({'Show5GSwitch':True},[])
                more=field_basis(data,[])
                self.assertLessEqual(len(more),1200)
                self.assertTrue(more==expected or more.startswith(expected+'|'))
                self.assertTrue(more.startswith(basic))

    def test_network_masks_keep_roles_separate_and_private(self):
        def payload(settings):
            report=field_basis(settings,[])
            self.assertLessEqual(len(report),1200)
            parts=report.split('|')
            self.assertIn(len(parts),(6,7,8))
            return parts[7] if len(parts)==8 else ''
        self.assertEqual(payload({'apns':[{'type-mask':17,'AllowedProtocolMask':3,
            'AllowedProtocolMaskInRoaming':1,'username':'private','password':'private'}]}),'D3-1---T3-1---')
        apn={'type-mask':1,'AllowedProtocolMask':1,'configuration':[
            {'type-mask':16,'AllowedProtocolMask':2,'enableXLAT464':True},
            {'type-mask':16,'AllowedProtocolMask':3,'AllowedProtocolMaskInDomesticRoaming':1},
            {'tech-type-mask':4,'AllowedProtocolMask':1}]}
        s={'apns':[apn],'AttachAPN':{'3GPP':[{'apn':'not-published.test','AllowedProtocolMask':3}]}}
        self.assertEqual(payload(s),'B3-----D1-----t2----1t31----')
        self.assertNotIn('not-published',field_basis(s,[]))
        apn['configuration'].reverse()
        self.assertEqual(payload(s),'B3-----D1-----t2----1t31----')
        self.assertEqual(payload({'apns':[{'type-mask':16,'AllowedProtocolMask':False},
            {'type-mask':16,'AllowedProtocolMask':0},{'type-mask':16,'AllowedProtocolMask':'3'}]}),'T0-----Tx-----')
        self.assertEqual(payload({'apns':[{'type-mask':4,'AllowedProtocolMaskInRoamingLTE':3,
            'AllowedProtocolMaskInRoamingUMTS':2,'enableXLAT464':False}]}),'M---230')
        self.assertEqual(payload({'AttachAPN':{'3GPP':{'AllowedProtocolMask':2}}}),'A2-----')
        for category in (True,False,-1,2**32,'17',None,[17],{}):
            self.assertEqual(payload({'apns':[{'type-mask':category,'AllowedProtocolMask':3}]}),'')
        self.assertEqual(payload({'apns':[{'type-mask':1,'AllowedProtocolMask':3}]*65}),'')
        self.assertEqual(payload({'apns':[{'configuration':[apn]*129}]}),'')
        self.assertEqual(payload({'apns':[{'type-mask':1,'apn':'web'}]}),'')
        data=[{'type-mask':21,'AllowedProtocolMaskInRoaming':i,'AllowedProtocolMask':j} for i in range(4)for j in range(4)]
        self.assertEqual(payload({'apns':data}),'')
        self.assertEqual(payload({'apns':[{'type-mask':1},{'type-mask':1,'AllowedProtocolMask':3}]}),'D------D3-----')

    def test_service_forms_are_classified_without_guessing_an_address(self):
        def terms(name):
            return self.trace({'IMSConfig':{'ConferenceCalling':{'conferenceServer':name}}})[1]
        plain="mmtel@conf-factory.ims.mnc000.mcc001.3gppnetwork.org"
        variable=plain.replace("000","${MNC}").replace("001","${MCC}")
        for prefix in ("", "sip:", "SIP:"):
            self.assertIn("meetfixed",terms(prefix+plain))
            self.assertIn("meetdynamic",terms(prefix+variable))
        for text in (plain+".test",plain.replace("000","00"),variable.replace("${MNC}","000"),
                     "sips:"+plain, "sip:bad@"+plain, "", " " * 401 + variable, {"key":plain}):
            self.assertFalse(terms(text)&{"meetfixed","meetdynamic"})
        def grant(url):
            return self.trace({"CarrierEntitlements":{"ServerAddress":url}})[1]
        host="aes.mnc000.mcc001.pub.3gppnetwork.org"
        self.assertIn("grantformat",grant("https://"+host+"/plan"))
        for address in ("https://"+host+".test", "https://private@"+host, "not a url", "https://"+host+":0"):
            self.assertNotIn("grantformat",grant(address))

    def test_plan_and_service_rules_keep_only_roles(self):
        rule={'DataOnlySubscription':True,'DataOnlySubscriptionActions':False,
              'SupportsSimWithNoMsisdn':False,'UserCanReinitiateActivation':True,
              'VVMPasswordChangesSupported':False,'PushSettings':{'VVMTopic':'private'},
              'CellularPlanSettings':{'DataPlanProfileURL':'https://example.test/never-copy',
                                      'RequestUrls':{'GetSubscriptionDetails':'private'}},
              'CellularPlanProvisioningSettings':{'test':1},
              'PrimaryDeviceGetsProvisioningInformation':False,
              'CellularDataPlanSettings':{'carrier':'test'},
              'RemoteCardProvisioningSettings':{'test':True},'SMSUseLocalTZ':True,
              'VoicemailPasswordResetPhoneNumber':'private','SupportedPLMNs':['example.test']}
        tags=self.trace(rule)[1]
        self.assertLessEqual({'+onlydata','-onlyactions','-nomsisdn','+repeatsetup','-vmpass','vmtopic',
            'planinfo','planquery','setupplan','-primarysetup','dataplan','esimsetup','+smszone','vmreset','plmns'},tags)
        self.assertNotRegex(','.join(tags),'private|example|https|never-copy')
        typed={'CellularDataPlanSettings':{},'PushSettings':{'VVMTopic':'  '},'CellularPlanSettings':[],
               'DataOnlySubscription':1,'VVMPasswordChangesSupported':'true','SupportedPLMNs':{}}
        self.assertFalse(self.trace(typed)[1]&{'dataplan','vmtopic','+onlydata','+vmpass','plmns'})

    def test_public_operator_codes_never_become_subscriber_records(self):
        def terms(numbers):
            tags=self.trace({'SupportedSIMs':numbers})[1]
            self.assertNotRegex(','.join(tags),'23415|23455')
            return tags&{'onenetwork','severalnetworks'}
        self.assertEqual(terms(['23415','23415']),{'onenetwork'})
        self.assertEqual(terms(['23415','23455']),{'severalnetworks'})
        for value in (['23415','2341500000000'],['23415','00101'],['23415','2341X'],['23415']*513,[],{},'23415'):
            self.assertEqual(terms(value),set())

    def test_explicit_audio_and_legacy_fields_do_not_change_settings(self):
        values={'IMSConfig':{'ussdEnabled':False,'Media':{'PreferredAMRWBMode':8,'PreferredAMRNBMode':0,
                'ModeSetAMRWB':'2, 1, 0, 0','ModeSetAMRNB':'0,9','SupportAMRNB':False},
                'Signaling':{'DropRegistrationOnSRVCC':True}},'ShowVoiceRoamingSwitch':False}
        _,tags,_,row=self.trace(values)
        self.assertTrue({'-uims','+srvcc','-voicepref','-legacy','widem8','narrowm0','wides012'}<=tags)
        self.assertFalse(any(t.startswith('narrows') for t in tags))
        self.assertEqual(row['USSD через IMS'],'Нет данных')
        self.assertEqual(row['Передача звонка между сетями'],'Нет данных')
        self.assertEqual(row['EVS'],'Нет данных')
        _,tags,_,_=self.trace({'IMSConfig':{'ussdEnabled':0,'Media':{'PreferredAMRWBMode':True,'PreferredAMRNBMode':8,
            'ModeSetAMRWB':'5555555555555555555','ModeSetAMRNB':'0,1550'}}})
        self.assertFalse(any(t.startswith(('wide','narrow')) or 'uims' in t for t in tags))

    def test_exact_wifi_name_fragments_and_private_alternatives(self):
        for number, ending in enumerate(('WiFiCall','WiFi','Wi-Fi','WLAN Call','WiFi Call','VoWiFi','WiFi Calling'),1):
            where,tags,_,row=self.trace({'WiFiOperatorNameSuffix':ending})
            self.assertIn('W'+str(number),tags)
            self.assertNotIn('suffix',tags)
            self.assertEqual(where[16],'-')
            self.assertEqual(row['Имя при Wi-Fi-звонке'],'Нет данных')
        _,tags,_,row=self.trace({'WiFiOperatorNameSuffix':'WiFi','OverrideOperatorWiFiName':'WiFi Line'},
                               {'WiFiOperatorNameSuffix':'WLAN Call'})
        self.assertIn('W4',tags)
        self.assertNotIn('W2',tags)
        self.assertEqual(row['Имя при Wi-Fi-звонке'],'WiFi Line')
        for alternative in ['WiFi 000123456','Wifi',' WiFiCall','WLAN Call\t',{'text':'WiFi'},1,False]:
            where,tags,_,_=self.trace({'WiFiOperatorNameSuffix':alternative})
            self.assertFalse(any(t.startswith('W') for t in tags))
            self.assertNotIn('000123456',str(tags))
            self.assertEqual(where[16],'-')

    def test_xcap_flags_have_a_closed_alphabet_and_never_fill_ussd(self):
        values={'supported':True,'SupportsCW':False,'SupportsCLIR':True,'SupportsCB':1,
                'User':'anonymous-11223344','Domain':'fake.domain'}
        where,tags,_,row=self.trace(dict(IMSConfig=dict(XCAP=values)))
        self.assertIn('X101-',tags)
        self.assertNotIn('stack',tags)
        self.assertEqual(row['USSD через IMS'],'Нет данных')
        self.assertEqual(where[13],'-')
        self.assertNotIn('11223344',str(tags))
        self.assertNotIn('fake',str(tags))
        for state,mask in [(False,'X0---'),(True,'X1---')]:
            _,tags,_,_=self.trace(dict(IMSConfig=dict(XCAP=dict(supported=state,SupportsCW='yes'))))
            self.assertIn(mask,tags)
        for alternate in [1,'true',[],{'enabled':True}]:
            _,tags,_,_=self.trace(dict(IMSConfig=dict(XCAP=dict(supported=alternate,SupportsCB=True))))
            self.assertIn('stack',tags)
            self.assertFalse(any(s.startswith('X') for s in tags))

    def test_evs_bitrate_requires_an_explicit_pair_and_is_not_a_codec(self):
        for band,tag in [('nb-wb','Lw'),('nb-swb','Ls')]:
            fields=dict(EVSHardBwLimit=band,EVSHardBrLimit='5.9-24.4')
            _,tags,_,row=self.trace(dict(IMSConfig=dict(Media=fields)))
            self.assertIn(tag,tags)
            self.assertFalse(tags.intersection({'wb','swb'}))
            self.assertEqual(row['EVS'],'Нет данных')
        for fields in [dict(EVSHardBwLimit='nb-wb',EVSHardBrLimit=24.4),
                       dict(EVSHardBwLimit='nb-wb',EVSHardBrLimit='5.9-24.4x'),
                       dict(EVSHardBrLimit='5.9-24.4')]:
            _,tags,_,_=self.trace(dict(IMSConfig=dict(Media=fields)))
            self.assertFalse(tags.intersection({'Lw','Ls'}))
            self.assertEqual('wb' in tags,'EVSHardBwLimit' in fields)

    def test_no_service_numbers_or_other_sim_addresses(self):
        raw={'PhoneNumberRegistrationGatewayAddress':['+999123456789','+999123456788','+999123456789'],
             'VoicemailPilotNumber':'','MVNOOverrides':{'123456789123456789':{
             'OverrideConfiguration':{'CarrierEntitlements':{'ServerAddress':'https://other.invalid/private'}}}}}
        fact=field_basis(raw,[])
        self.assertIn('regcount2',fact)
        self.assertIn('blankvm',fact)
        self.assertIn('simserver',fact)
        self.assertNotIn('invalid',fact)
        self.assertNotIn('123456',fact)
        self.assertNotIn('regcount',field_basis({'PhoneNumberRegistrationGatewayAddress':['Test', '9999']},[]))

    def test_exact_key_order_and_optional_overlay(self):
        labels=json.loads((ROOT/'app/Assets/GuideExamples.json').read_bytes())['fields']
        self.assertEqual(len(_FIELD_KEYS),31)
        self.assertEqual([k for k,_ in describe({'Present':1})],labels)
        for i,path in enumerate(_FIELD_KEYS):
            with self.subTest(key=path):
                data=False
                for p in reversed(path):
                    data={p:data}
                where,*_=self.trace(data)
                self.assertEqual(where[i],'p')
                where,*_=self.trace({'Other':False},data)
                self.assertEqual(where[i],'b')
        files={'carrier.plist':plistlib.dumps({'Show5GSwitch':False}),
               'overrides_V53x.plist':plistlib.dumps({'Show5GSwitch':True})}
        settings,facts=profile_details(files,'V53AP')
        self.assertIs(settings['Show5GSwitch'],False)
        self.assertEqual(facts['fieldBasis'].split('|')[1][9],'p')

    def test_whole_replaced_parent_cannot_restore_an_old_path(self):
        where,tags,_,values=self.trace({'IMSConfig':{'Voice':{'EnableVolteByDefault':True}}},{'IMSConfig':'bad'})
        self.assertEqual(where[0],'?')
        self.assertEqual(values['VoLTE по умолчанию'],'Нет данных')
        self.assertIsNone(field_basis({},[]))

    def test_secondary_preference_is_not_a_primary_preference(self):
        where,signals,_,values=self.trace(dict(
            TechSettingsSecondaryOverlay=dict(iRatPolicies=dict(PreferredTechnology='wifi')),
            TechSettings=dict(iRatPolicies=dict(PreferredTechnologyInRoaming='ims'))))
        self.assertEqual(where[3:5],'-p')
        self.assertIn('prefwifi',signals)
        self.assertEqual(values['Приоритет звонков'],'Не задан')
        self.assertEqual(values['Приоритет в роуминге'],'IMS')

    def test_technology_specific_apn_is_not_an_active_apn(self):
        settings={'apns':[{'technology-mask':3,'configuration':[
            {'type-mask':17,'apn':'data.example'},{'type-mask':1,'apn':'Data.Example'},
            {'type-mask':4,'apn':'mms.test'},{'type-mask':4,'apn':'me@example.com'},
            {'type-mask':1,'apn':'identifier.123456789'}, {'type-mask':True,'apn':'bogus'}]}]}
        _,tags,names,values=self.trace(settings)
        self.assertEqual(names,['data.example','data.example','mms.test'])
        self.assertTrue({'invalid1','invalid4'}<=tags)
        for label in ('APN интернета','Режим модема','APN для MMS'):
            self.assertEqual(values[label],'Нет данных')
        self.assertNotIn('example.com',field_basis(settings,[]))

    def test_invalid_or_empty_is_distinct_from_unknown(self):
        _,tags,names,_=self.trace({'apns':[{'type-mask':17,'apn':''},{'type-mask':4,'apn':1}],
                                  'APNEditabilityTypemaskNew':'bad'})
        self.assertEqual(set(tags),{'blank1','blank16','invalid4','edit','vmclear'})
        _,tags,names,_=self.trace({'apns':[{'configuration':[{'type-mask':1,'apn':'a'}]*513}]})
        self.assertIn('cap',tags)
        self.assertEqual(names,['','',''])
        _,_,names,_=self.trace({'apns':[{'configuration':[{'type-mask':1,'apn':i}for i in 'abdc']}]})
        self.assertEqual(names[0],'*')

    def test_role_evidence_counts_only_typed_records(self):
        def read(entries):
            fields=field_basis({'apns':entries},[])
            self.assertLessEqual(len(fields),1200)
            return set(fields.split('|')[2].split(','))
        self.assertIn('R303',read([{'type-mask':1},{'type-mask':16},{'type-mask':131072}]))
        self.assertIn('R140',read([{'type-mask':1}]*64))
        self.assertIn('P300200',read([{'configuration':[{'type-mask':17}]*512}]))
        self.assertIn('P701001',read([{'type-mask':17,'configuration':[{'type-mask':4}]}]))
        for items in ([{'tech-type-mask':1}], [{'type-mask':1,'configuration':[]}],
                      [{'type-mask':1,'configuration':[{'tech-type-mask':4}]}],
                      [{'apn':'root','configuration':[{'type-mask':17}]}],
                      [{'type-mask':1,'configuration':[{'type-mask':True}]}],
                      [{'type-mask':1,'configuration':[{'type-mask':4}]*513}],
                      [{'type-mask':1}]*65, [{'type-mask':0},{'type-mask':16,'configuration':{}}]):
            self.assertFalse(any(t[0] in 'RP' for t in read(items) if t))

    def test_classified_sms_domains_require_an_exact_dictionary(self):
        def marks(sms):
            raw=field_basis({'IMSConfig':{'SMS':{'SupportedDomains':sms}}},[])
            self.assertNotIn('private-domain',raw)
            return set(raw.split('|')[2].split(','))
        self.assertIn('D001--',marks({'GSM':False,'LTE':True,'UMTS':False}))
        self.assertIn('D00110',marks({'GSM':False,'LTE':True,'UMTS':False,'NR':True,'EHRPD':False}))
        for invalid in ({},{'LTE':1},{'LTE':'true'},{'LTE':False,'private-domain':False},
                        {'LTE':True,'WiFi':False},{'WLAN':True},{'LTE':None}):
            self.assertIn('domains',marks(invalid))
            self.assertFalse(any(m.startswith('D') for m in marks(invalid)))

    def test_only_one_literal_amr_record(self):
        def read(codecs):
            base={'IMSConfig':{'Media':{'AudioCodecs':codecs}}}
            return set(field_basis(base,[]).split('|')[2].split(','))
        item={'EncodingName':'AMR'}
        self.assertIn('C1',read({'PayloadTypeItem':item}))
        for shape in ({'PayloadTypeItem':dict(item,Variants=[{'EncodingName':'EVS'}])},
                      {'PayloadTypeItem':item,'Other':item}, {'Name':item},
                      {'PayloadTypeItem':{'EncodingName':'AMR-WB'}}, {'PayloadTypeItem':dict(item,Other={})}):
            self.assertNotIn('C1',read(shape))

    def test_related_facts_are_distinct(self):
        trace,tags,_,values=self.trace(dict(Show4GSwitch=False,SupportsImsCapability=True,
            Enable5GStandaloneByDefault=1,IMSConfig=dict(SMS=dict(SupportedDomains=dict(LTE=True)))))
        self.assertEqual(trace[11:13],'p-')
        self.assertEqual((values['SMS через IMS в Wi-Fi'],values['Выбор 4G при 5G']),('Нет данных','Нет данных'))
        self.assertEqual(tags,{'+ims','-four','stack','D--1--','msg','+sms4','apnnone'})
        self.assertIn('apnzero',self.trace({'apns':[]})[1])
        self.assertFalse(self.trace({'apns':'bad'})[1] & {'apnnone','apnzero'})

    def test_unknown_addresses_are_not_copied(self):
        clues=field_basis({'WiFiOperatorNameSuffix':'test@example.invalid',
                           'VoicemailPilotNumber':'+79000000000',
                           'CarrierEntitlements':{'ServerAddress':'https://example.test/secret?token=3'},
                           'PhoneNumberRegistrationGatewayAddress':'12345678'},[])
        for value in ('example','secret','790','1234','token'):
            self.assertNotIn(value,clues)

    def test_failure_does_not_change_raw_profile(self):
        payload={'carrier.plist':plistlib.dumps({'Show5GSwitch':True})}
        with patch('profile_info.field_basis',side_effect=ValueError):
            data,evidence=profile_details(payload,'v53')
        self.assertEqual(data,{'Show5GSwitch':True})
        self.assertNotIn('fieldBasis',evidence)
        row=dict(path='test',identifier='com.apple.Example',version='74.0')
        entry=display(row,'Ошибка проверки',(('test','x'),),evidence={'fieldBasis':'1','systemBasis':'x'})
        self.assertFalse(entry['features'])
        self.assertIsNone(entry['fieldBasis'])
        self.assertIsNone(entry['systemBasis'])

    def test_layers_keep_zero_and_missing_distinct(self):
        settings=dict(Show5GSwitch=False,DataIndicatorOverrideForLTE='LTE',
                      TechSettings=dict(iRatPolicies=dict(PreferredTechnology='wifi')),
                      IMSConfig=dict(SMS=dict(SupportedDomains=dict(LTE=True,WiFi=1))))
        result=catalog_facts.encode_layer(settings)
        self.assertEqual(len(result),31)
        self.assertEqual(''.join(result[i]for i in (0,3,9,11,12,22)),'-w01-l')
        self.assertEqual(catalog_facts.encode_layer({'DataIndicatorOverrideForLTE':'private'}),'-'*31)

    def test_optional_context_cannot_cancel_verification_or_hide_cancellation(self):
        rec=dict(hardware='V53AP',device='iPhone18,1')
        self.assertIsNone(catalog_facts.read_layers(object(),rec))
        class Image:
            def carrier_directory(self):
                raise OSError()
        self.assertIsNone(catalog_facts.read_layers(Image(),rec))
        with patch.object(Image,'carrier_directory',side_effect=ReadStopped('stop')):
            self.assertIsNone(catalog_facts.read_layers(Image(),dict(rec,source_type='ota')))
            with self.assertRaises(ReadStopped):
                catalog_facts.read_layers(Image(),rec)

    def test_layers_use_only_the_requested_device(self):
        def folder(rows):
            children=[SimpleNamespace(get_name=lambda n=n:n,get_file_mode=lambda:stat.S_IFREG,payload=p)
                      for n,p in rows.items()]
            return SimpleNamespace(get_file_mode=lambda:stat.S_IFDIR,get_number_of_sub_file_entries=lambda:len(children),
                                   get_sub_file_entry=children.__getitem__)
        paths={'public/Default.bundle':folder({'carrier.plist':{'ShowVolteSwitch':True},
                                              'overrides_v53.plist':{'ShowVolteSwitch':False},
                                              'overrides_v54.plist':{'Show5GSwitch':True}}),
               '/System/Library/CountryBundles/iPhone/Russia.bundle':folder({'carrier.plist':{'Show5GSwitch':False}})}
        image=SimpleNamespace(carrier_directory=lambda:(None,None),carrier_path='public',_plist=lambda i:i.payload,
                              _volume=SimpleNamespace(get_file_entry_by_path=paths.get))
        base,ru,by=catalog_facts.read_layers(image,dict(hardware='v53',device='iPhone18,1')).split('|')
        self.assertEqual((base[1],base[9],ru[1],ru[9],by[9]),('0','-','-','0','-'))
        pad=catalog_facts.read_layers(image,dict(hardware='v54',device='iPad13,2')).split('|')
        self.assertEqual((pad[0][1],pad[1][9]),('1','-'))

class FieldOrigins(unittest.TestCase):
    def test_connection_sections(self):
        from profile_info import _connection_facts
        example={"entry": [1, True, "private-example"]}
        def view(tech):
            raw=field_basis({"TechSettings":tech},[])
            self.assertNotIn("private-example",raw)
            return set(raw.split("|")[2].split(","))
        self.assertIn("T--",view({}))
        def declared(a, b):
            return {"IKE":{"Proposals":[{"EncryptionAlgorithm":x} for x in a]},
                    "ChildSAs":{"FirstChild":{"ChildProposals":[{"EncryptionAlgorithm":x} for x in b]}}}
        first, second = 'AES-128', 'AES-256'
        for i,j,tag in [([first], [[second]], 'TAB'), ([second,second], [[first,second]],'TBC'),
                        ([[second,first]], [first,first],'TCA'), ([[second]], [],'TBx'),
                        ([first,'future'], [[first,'private-example']],'Txx'),
                        ([first,[]],[[second,{}]],'Txx'),([True],[1],'Txx')]:
            self.assertIn(tag,view(declared(i,j)))
        self.assertIn('Txx',view({'IKE':{'Proposals':'test'},'ChildSAs':{'FirstChild':[]}}))
        self.assertIn("Tx-",view({"IKE": example}))
        self.assertIn("T-x",view({"ChildSAs": example}))
        self.assertIn("Txx",view({"IKE": example, "ChildSAs": example}))
        self.assertNotIn("tech",view({"IKE": example}))
        for invalid in [None,True,{},[],{"x":"x"*8192},{"x":[1]*65},{"x":b"bytes"},{"x":2**68}]:
            self.assertIn("tech",view({"IKE": invalid}))
        cyclic={}
        cyclic["one"]=cyclic
        self.assertEqual(_connection_facts({"IKE":cyclic}),"tech")
        key={"IKE":example}
        self.assertEqual(describe({"TechSettings":key}),describe({"TechSettings":{}}))

    @staticmethod
    def modem():
        cells=[('string','unused'),('string','unused'),('string','SMSoIMS')]
        cells.extend([('bool','false')]*5+[('bool','true')])
        code=['<QIMF><app_field id="ACCEPT_CONTACT_BASE" type="struct">']
        for i,(category,value) in enumerate(cells):
            if i in (7,8):
                code.append('<!-- '+('WLAN' if i==7 else 'Enabled')+' -->')
            code.append('<struct_app_field type="'+category+'" value="'+value+'"/>')
        return (''.join(code)+'</app_field></QIMF>').encode()

    def test_variant_has_no_effect_on_base_or_subscriber_data(self):
        item={'SupportedSIMs':['private'],'OverrideConfiguration':{'Show5GSwitch':True,
               'apns':[{'type-mask':1,'apn':'public.test'},{'type-mask':16,'apn':'user.1234567'}],
               'PhoneNumberRegistrationGatewayAddress':'+12005550101','VoicemailPilotNumber':'5555'}}
        values={'MVNOOverrides':{'private':item}}
        trace=field_basis(values,[])
        self.assertEqual(trace.split('|')[-1],'9=on;14=public.test;28=short')
        self.assertEqual(list(describe(values))[9][1],'Нет данных')
        self.assertNotIn('private',trace)
        self.assertNotIn('1234567',trace)
        self.assertNotIn('5555',trace)
        self.assertEqual(len(field_basis({'MVNOOverrides':{str(i):item for i in range(49)}},[]).split('|')),6)

    def test_literal_not_a_sim_outcome(self):
        from profile_info import _ims_service
        xml=self.modem()
        self.assertEqual(_ims_service(xml),('-xmlwlan','+xmlsms'))
        data={'carrier.plist':plistlib.dumps({'Show4GSwitch':False}),'carrier.ims':xml}
        settings,facts=profile_details(data,'v53')
        self.assertIn('-xmlwlan',facts['fieldBasis'])
        self.assertEqual(dict(describe(settings))['SMS через IMS в Wi-Fi'],'Нет данных')

    def test_nonliteral_ambiguous_and_unsafe_structs_ignored(self):
        from profile_info import _ims_service
        xml=self.modem()
        duplicate=xml[:-7]+xml[6:]
        for item in (None,44,b'',xml*2048,xml[:14],xml.replace(b'WLAN',b'4G'),
                     xml.replace(b'Enabled',b'WLAN'),xml.replace(b'SMSoIMS',b'VoLTE'),
                     xml.replace(b'true',b'1'),xml.replace(b'bool',b'string'),
                     xml.replace(b'ACCEPT_CONTACT_BASE',b'OTHER'),duplicate,
                     b'<!DOCTYPE QIMF>'+xml,xml.replace(b'WLAN',b'WLAN\x00')):
            self.assertEqual(_ims_service(item),())

    def test_carrier_label_indexes_and_supplemental_flags(self):
        import hashlib
        from profile_info import CARRIER_LABELS
        self.assertEqual(len(set(CARRIER_LABELS)),len(CARRIER_LABELS))
        sequence=json.dumps(CARRIER_LABELS[:589],ensure_ascii=False,separators=(',',':')).encode()
        self.assertEqual(hashlib.sha256(sequence).hexdigest(),'4ff642cc2842eaed1f284c0e7548e59d3695281f1a26d0f32a4b21215c57cdfe')
        prefix=json.dumps(CARRIER_LABELS[:572],ensure_ascii=False,separators=(',',':')).encode()
        self.assertEqual(hashlib.sha256(prefix).hexdigest(),'259b3e7cc23cda56135ce5333c5238f9bd63b77f21e95151682b97bf822431d5')
        example={'CarrierName':'epic','IMSConfig':{'AllowHandoverWithoutIMSVoiceService':False},
                 'TechSettings':{'AllowHandOverFromDataModeList':['LTE']},'VVMIgnoresIntlDataRoaming':True,
                 'SupportsIMSSignalingIndication':1,'EnableLTEAfterUpgrade':False,
                 'MMS':{'OnWhileDataOff':True},'SMSSettings':{'UseAlternateVVMPort':0}}
        base=describe(example)
        data=field_basis(example,[])
        labels=set(data.split('|')[2].split(','))
        self.assertTrue({'fromlte','+vmdata','-woims','-ltelater','+mmsoff',
                         'brand'+str(CARRIER_LABELS.index('epic'))}<=labels)
        self.assertFalse(any('vmport' in t or 'imssign' in t for t in labels))
        self.assertNotIn('epic',data)
        self.assertEqual(describe(example),base)
        for i,name in enumerate(CARRIER_LABELS):
            self.assertIn('brand'+str(i),field_basis({'CarrierName':name},[]).split('|')[2].split(','))
        for label in ('','name@example.test','+79990001122','Account: token','epic ',['epic'],{},None,2):
            encoded=field_basis({'CarrierName':label},[])
            self.assertNotIn('brand',encoded)
            self.assertNotIn('token',encoded)
        for value in (['LTE','NR'],['lte'],{},'LTE',[],None):
            encoded=field_basis({'TechSettings':{'AllowHandOverFromDataModeList':value}},[])
            self.assertNotIn('fromlte',encoded)

    def test_additional_service_facts_are_separate_and_typed(self):
        fixture={'SupportsSupplementaryServicesOverIMS':True,
            'SMSSettings':{'TransportFallback':False,'UseIMSDuringCSCall':1},
            'com.apple.voicemail.imap':{'UsesSSL':True,'UsesMWI':False},
            'IMSConfig':{'SMS':{'SupportedDomains':{'LTE':False,'UMTS':True,'NR':0}},
                         'Media':{'AudioCodecs':{'96':{'EncodingName':'AMR-WB'},'97':{'EncodingName':'PrivateText'}}}}}
        before=describe(fixture)
        parts=field_basis(fixture,[]).split('|')
        tags=set(parts[2].split(','))
        self.assertTrue({'-smstransport','+ssims','+vmssl','-vmmwi','-sms4','+sms3','amrwb'}<=tags)
        self.assertEqual(parts[1][12],'-')
        self.assertFalse(any('sms5' in t or 'smsoncall' in t or 'PrivateText' in t for t in tags))
        self.assertEqual(before,describe(fixture))

    def test_related_alternate_switches_not_used_for_eligibility(self):
        s={'IMSConfig':{'allowCSFBInVolteMode':False,'SMS':{'NR':True,'LTE':True,'SMSBundleToVoice':False}},
           'EnableVoNRByDefault':True,'ShowVoNRSwitch':True,
           'TechSettings':{'WiFiCallingControlsAlliWLanServices':True}}
        code=field_basis(s,[])
        for tag in ('+oldlte','+oldnr','-fallback','+oldvonr','-voicemsg','+nrmenu','+wifiall'):
            self.assertIn(tag,code)
        values=list(describe(s))
        for index in (11,12,19,23,24):
            self.assertEqual(values[index][1],'Нет данных')

    def test_empty_pilot_alternate_apn_and_limits(self):
        data={'VoicemailPilotNumber':'','RoamingVoicemailPilotNumber':'1122',
              'APNEditabilityTypemaskNew':17,'AttachAPN':{'3GPP':{'apn':'not-published.test'}},
              'apns':[{'configuration':[{'type-mask':1,'apn':'-bad'}]}]}
        code=field_basis(data,[])
        for tag in ('blankvm','vmabroadshort','+editdata','+editshare','-editpicture','attach','invalid1'):
            self.assertIn(tag,code)
        for word in ('1122','not-published','-bad'):
            self.assertNotIn(word,code)
        self.assertIn('cap',field_basis({'apns':[{}]*161},[]))

    def test_nested_apn_roles_are_not_invented_from_a_technology_mask(self):
        def facts(entries):
            trace=field_basis({'apns':entries},[])
            self.assertNotIn('private-example',trace)
            return set(trace.split('|')[2].split(','))
        fixture=[{'configuration':[{'type-mask':17,'apn':'web'},{'type-mask':2,'apn':'private-example'},
                                   {'type-mask':131072}]},{'type-mask':2}]
        self.assertTrue({'P301003','vmbranch','vmrole','imsbranch'}<=facts(fixture))
        self.assertIn('P702003',facts([*fixture,{'type-mask':4}]))
        extra=facts([*fixture,{'tech-type-mask':4}])
        self.assertIn('techonly',extra)
        self.assertFalse(any(t.startswith(('routes','P'))for t in extra))
        self.assertEqual(facts([{'configuration':[{'tech-type-mask':131074}]}]) &
                         {'techonly','vmrole','vmbranch','imsbranch'},{'techonly'})
        for invalid in [True,'4',-1,2**32,1.0,{}]:
            with self.subTest(invalid=invalid):
                for entries in [[*fixture,{'type-mask':invalid}],
                                [{'configuration':[{'type-mask':invalid}]}]]:
                    self.assertFalse(any(t.startswith(('routes','P'))for t in facts(entries)))
        for entries in [fixture*33,[{'configuration':[]}],[{'configuration':[{'type-mask':17}]*513}],
                        [{'configuration':'error'}],[{'configuration':[{'type-mask':17,'configuration':[]}]}]]:
            self.assertFalse(any(t.startswith(('routes','P'))for t in facts(entries)))


    def test_static_mmsc_exact_values_only(self):
        import hashlib
        from profile_info import MMS_CENTERS
        self.assertEqual(len(set(MMS_CENTERS)),len(MMS_CENTERS))
        sequence=json.dumps(MMS_CENTERS[:395],ensure_ascii=True,separators=(',',':')).encode()
        self.assertEqual(hashlib.sha256(sequence).hexdigest(),'a84de0feac64c998010428e8c2ee7a6525f304da44df7d68f19340eff6e508be')
        prefix=json.dumps(MMS_CENTERS[:378],ensure_ascii=True,separators=(',',':')).encode()
        self.assertEqual(hashlib.sha256(prefix).hexdigest(),'95220c579e7a01488f0fe3848060d8ba9476cac81f8f2597596451261187da2f')
        alphabet='0123456789abcdefghijklmnopqrstuvwxyz'
        fields=('MaxMessageSize','MaxRecipients','MaxImageDimension','MaxVideoBitrate')
        def check(data):
            trace=field_basis({'MMS':data},[])
            self.assertNotIn('private-example',trace)
            self.assertNotIn('http:',trace)
            self.assertNotIn('https:',trace)
            return set(trace.split('|')[2].split(','))
        for i,(address,*rest) in enumerate(MMS_CENTERS):
            proxy=rest.pop()
            data={'MMSC':address,**{k:v for k,v in zip(fields,rest,strict=True) if v}}
            if proxy:data['Proxy']='private-example'
            ref='Z'+alphabet[i//36]+alphabet[i%36]
            self.assertIn(ref,check(data))
            if not proxy:self.assertIn(ref,check({**data,'Proxy':''}))
            for feature,value in [('MaxRecipients',True),('MaxMessageSize',-1),('MaxImageDimension',0),
                                  ('MMSC',address+'?private-example'),('MMSC','https://id:private-example@example.test'),
                                  ('MMSC',{}),('Proxy',[])]:
                tags=check({**data,feature:value})
                self.assertIn('mms',tags)
                self.assertFalse(any(t.startswith('Z')for t in tags))

    def test_distinct_mail_service_and_complete_apn_scan(self):
        def tags(**settings):
            value=field_basis(settings,[])
            self.assertNotIn('private-example',value)
            return set(value.split('|')[2].split(','))
        for literal,expected in [('IMAP','vim'),('none','vno'),('private-example','vvm'),
                                 ('imap','vvm'),('none.domain','vvm'),(' ',None),([],None),({},None),(33,None)]:
            found=tags(VisualVoicemailServiceName=literal)
            self.assertEqual(found & {'vvm','vim','vno'}, {expected} if expected else set())
        child={'type-mask':1}
        parent={'configuration':[child]}
        self.assertIn('vmclear',tags(apns=[parent,child]))
        self.assertIn('vmclear',tags(apns=[{'type-mask':17}]))
        for row in [dict(parent,apn='private-example'),{'type-mask':3},{'tech-type-mask':2},
                    {'configuration':[{'type-mask':2}]},{'configuration':[{'tech-type-mask':1}]},
                    {'type-mask':False},{'type-mask':-1},{'configuration':[parent]},{}]:
            self.assertNotIn('vmclear',tags(apns=[child,row]))
        self.assertNotIn('vmclear',tags(apns=[]))
        self.assertNotIn('vmclear',tags(apns=[child]*65))
        self.assertNotIn('vmclear',tags(apns=[{'configuration':[child]*513}]))
        self.assertIn('simcriteria',tags(SupportedSIMs=['private-example']))
        self.assertIn('simcriteria',tags(SupportedSIMs=['999']))
        self.assertNotIn('simcriteria',tags(SupportedSIMs=['25020']))
        self.assertNotIn('simcriteria',tags(SupportedSIMs=['']))
        self.assertNotIn('simcriteria',tags(SupportedSIMs=[1]))

    def test_incomplete_ota_layers_do_not_leak_across_devices(self):
        data=dict(device='iPhone14,2',build='22H124',hardware='d63',source_type='ota')
        base='0'+'-'*30
        one=SimpleNamespace(system_policy='|'.join([base]*3),_identity=('iPhone14,2','22H124','d63'))
        for key,value in (('device','iPhone14,3'),('hardware','D64AP'),('build','22H123')):
            self.assertIsNone(catalog_facts.read_layers(one,{**data,key:value}))
        self.assertEqual(catalog_facts.read_layers(one,data),one.system_policy)

    def test_ota_context_without_necessary_anchors(self):
        from carrier_cdn import ota_archive as oa
        sample=catalog_facts.OTAContext('D63AP')
        sample.prepare(b'invalid',b'',oa.BASE)
        self.assertTrue(sample.invalid)
        self.assertIsNone(sample.policy())
        sample=catalog_facts.OTAContext('D63AP')
        with patch.object(oa,'bom_carriers',side_effect=ReadStopped('stop')):
            self.assertRaises(ReadStopped,sample.prepare,b'',b'',oa.BASE)
        self.assertIsNone(sample.policy())

    def example(self,malformed=False):
        from carrier_cdn import ota_archive as oa
        data=plistlib.dumps({'Show5GSwitch':False})
        zero=b'bad' if malformed else plistlib.dumps({'Show5GSwitch':True})
        primary=oa.BASE+b'Default.bundle/carrier.plist'
        r=oa.BASE.replace(b'Carrier Bundles',b'CountryBundles')+b'Russia.bundle/carrier.plist'
        b=r.replace(b'Russia.bundle',b'Belarus.bundle')
        expected={primary:(len(zero),oa.cksum(zero)),r:(len(data),oa.cksum(data)),b:(len(data),oa.cksum(data))}
        def entries(raw,prefix,*,context):
            return {k[len(prefix):].decode():v for k,v in expected.items() if k.startswith(prefix)}
        with patch.object(oa,'bom_carriers',side_effect=entries):
            item=catalog_facts.OTAContext('D63AP')
            item.prepare(b'',b'='+r+b'\n+'+b+b'\n',oa.BASE)
        self.assertFalse(item.invalid)
        self.assertEqual(item.refs,{b:r})
        return item,primary,r,zero,data

    def test_display_layers_never_enter_package_map(self):
        item,base,ru,first,second=self.example()
        item.take(base,70,first)
        self.assertIsNone(item.policy())
        item.take(b'carrier.plist',70,b'bad')
        item.take(ru,70,second)
        self.assertEqual([x[9]for x in item.policy().split('|')],['1','0','0'])
        item.take(ru,70,second)
        self.assertIsNone(item.policy())

    def test_reject_mismatch_or_opaque_display_layer(self):
        for kind,bad,flip in ((68,False,False),(70,True,False),(70,False,True)):
            item,base,ru,first,second=self.example(bad)
            item.take(base,kind,(first[:-1]+bytes([first[-1]^1]))if flip else first)
            item.take(ru,70,second)
            self.assertIsNone(item.policy())

    def test_stop_after_carrier_is_honoured(self):
        from carrier_cdn import ota_archive as oa
        item,*_=self.example()
        with patch.object(oa,'_entry',side_effect=ReadStopped('stop')):
            self.assertRaises(ReadStopped,item.tail,None)
        self.assertIsNone(item.policy())
        with patch.object(oa,'_entry',return_value=(b'file',70,6<<20,None)):
            item.tail(None)
        self.assertIsNone(item.policy())


if __name__=='__main__':
    unittest.main()
