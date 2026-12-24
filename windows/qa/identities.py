"""Synthetic USB replies only. Never read or save a real SIM identity."""
from __future__ import annotations

import asyncio
import os
import sys
import types
import tempfile
import plistlib
import unittest
from pathlib import Path
from unittest.mock import AsyncMock, patch

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT/'engine'), str(ROOT/'engine/lib')]
os.environ['USBMUXD_SOCKET_ADDRESS'] = '127.0.0.1:0'
os.environ['CARRIER_CDN_OFFLINE'] = '1'

import carrier_app as core
from carrier_cdn import index
from tools import read_phone_carrier_state as probe

SIM_A = (('25002' + '0' * 10), '89' + '1' * 17)
SIM_B = (('25020' + '1' * 10), '89' + '2' * 17)


def row(slot='kOne', *, mcc='250', mnc='02', pair=SIM_A):
    result = dict(MCC=mcc, MNC=mnc, Slot=slot, CFBundleVersion='73.0',
                  CFBundleIdentifier='com.apple.TEST', IsEmbedded=True)
    if pair:
        result.update({probe.IMSI_KEY: pair[0], probe.ICCID_KEY: pair[1]})
    return result


def observe(rows, values=None, serial='unit-test', close=None, missing=None):
    info = dict(ProductType='iPhone18,1', HardwareModel='V53AP', ProductVersion='27.2.1', BuildVersion='24B156')
    info.update(values or {})

    async def get(key=None):
        if missing and key in missing:
            raise missing[key]
        return info if not key else rows if key == 'CarrierBundleInfoArray' else info.get(key, '')

    device = types.SimpleNamespace(get_value=get, close=AsyncMock(side_effect=close))
    usb = types.SimpleNamespace(serial=serial, connection_type='USB')
    with patch('pymobiledevice3.usbmux.list_devices', new=AsyncMock(return_value=[usb])), \
         patch('pymobiledevice3.lockdown.create_using_usbmux', new=AsyncMock(return_value=device)):
        try:
            return asyncio.run(probe.read_states())['lines']
        finally:
            device.close.assert_awaited_once()


class HomeNetwork(unittest.TestCase):
    def test_exact_width_and_leading_zero(self):
        for network, code, expected in [('25002', 2, True), ('25020', '20', True),
                                        ('25002', '20', False), ('25020', '2', False),
                                        ('25701', 1, True), ('25710', '1', False),
                                        ('310002', '002', True), ('310002', '2', False),
                                        ('310002', '02', False), ('310020', '020', True)]:
            with self.subTest(network=network, code=code):
                self.assertEqual(probe.imsi_matches_plmn(network.ljust(15, '0'), network[:3], code), expected)

    def test_ambiguous_european_code_in_either_order(self):
        sources = [('root', *SIM_A), ('second', *SIM_B)]
        for ordering in (sources, sources[::-1]):
            for slot, code in enumerate(['2', '20']):
                self.assertEqual(probe.select_single_line_identity(ordering, '250', code),
                                 (sources[slot], False, ''))

    def test_incomplete_or_unexpected_fields(self):
        for identity, mcc, mnc in [('25002', '250', '02'), ('2' * 17, '222', '22'),
                                   ('２' * 15, '２２２', '２２'), ('2' * 15, '22', '22'),
                                   ('2' * 15, '222', '2222'), ('2' * 15, '222', None)]:
            self.assertFalse(probe.imsi_matches_plmn(identity, mcc, mnc))

    def test_root_cannot_select_other_network_on_esim_only_device(self):
        for mnc, found in [('20', SIM_A), ('2', SIM_B)]:
            line, = observe([row('kTwo', mnc=mnc, pair=None)],
                            {probe.IMSI_KEY: found[0], probe.ICCID_KEY: found[1]})
            self.assertFalse(core.valid_line(line))
            self.assertEqual(line['conflict_reason'], 'plmn_mismatch')

    def test_same_network_still_needs_unique_pair(self):
        line, = observe([row('kTwo', pair=None)], {
            probe.IMSI_KEY: SIM_A[0], probe.ICCID_KEY: SIM_A[1],
            probe.IMSI_KEY+'2': SIM_A[0][:-1]+'1', probe.ICCID_KEY+'2': SIM_B[1]})
        self.assertFalse(core.valid_line(line))
        self.assertEqual(line['conflict_reason'], 'ambiguous')

    def test_both_slots_without_identifiers(self):
        rows = [row('kTwo', mnc='20', pair=None), row(pair=None)]
        result = observe(rows, {
            probe.IMSI_KEY: SIM_A[0], probe.ICCID_KEY: SIM_A[1],
            probe.IMSI_KEY+'2': SIM_B[0], probe.ICCID_KEY+'2': SIM_B[1]})
        self.assertTrue(all(map(core.valid_line, result)))
        self.assertEqual([x['imsi'] for x in result], [SIM_B[0], SIM_A[0]])


class DeviceReport(unittest.TestCase):
    def test_partial_permission_is_not_an_absent_sim_field(self):
        from pymobiledevice3.exceptions import (UserDeniedPairingError, NotConnectedError,
                                                MissingValueError, GetProhibitedError)
        test = [([row()], 'GID1'), ([row(pair=None)], probe.IMSI_KEY),
                ([row(pair=None)], probe.ICCID_KEY)]
        for rows, key in test:
            for error in (UserDeniedPairingError('denied'), NotConnectedError('USB'), TimeoutError()):
                with self.subTest(key=key, kind=type(error).__name__):
                    with self.assertRaises(type(error)):
                        observe(rows,missing={key:error})
            for kind in (GetProhibitedError,MissingValueError):
                line, = observe(rows,missing={key:kind('missing',None,'27.3')})
                self.assertEqual(line['gid1'],'')
                self.assertEqual(core.valid_line(line), key=='GID1')

    def test_refused_log_channel_stops_the_operation(self):
        from pymobiledevice3.exceptions import UserDeniedPairingError
        import device_reconnect
        async def watch():
            state = {}
            with patch('pymobiledevice3.lockdown.create_using_usbmux',
                       new=AsyncMock(side_effect=UserDeniedPairingError("private"))):
                await core.watch_reset_answer('test','synthetic',asyncio.Event(),asyncio.Event(),state)
            self.assertNotIn('private',str(state))
            self.assertEqual(state.get('log_error'),'UserDeniedPairingError')
        session = device_reconnect.Observer(lambda *args:None)
        with device_reconnect.monitor(session):
            asyncio.run(watch())
            self.assertTrue(session.declined)
        self.assertFalse(device_reconnect.pairing_stopped())

    def test_driver_cleanup_cannot_cancel_an_independent_read(self):
        for error in (OSError("test"), asyncio.CancelledError()):
            with self.subTest(error=type(error).__name__):
                self.assertEqual(observe([], close=error), [])
                with self.assertRaisesRegex(RuntimeError,'SIM'):
                    observe([42], close=error)

    def test_pending_close_has_a_budget(self):
        events = []
        async def slow():
            try:
                await asyncio.sleep(.2)
                events.append("expired")
            finally:
                events.append("disposed")
        with patch.object(probe, 'CLOSE_TIMEOUT', .015, create=True):
            self.assertEqual(observe([], close=slow), [])
        self.assertEqual(events, ["disposed"])

    def test_parent_can_still_cancel_during_cleanup(self):
        async def exercise():
            ready = asyncio.Event()
            async def close():
                ready.set()
                await asyncio.sleep(.2)
            device=types.SimpleNamespace(close=AsyncMock(side_effect=close))
            cleanup = asyncio.create_task(probe.close_device(device))
            await asyncio.wait_for(ready.wait(), .75)
            cleanup.cancel()
            with self.assertRaises(asyncio.CancelledError):
                await cleanup
        asyncio.run(exercise())

    def test_bad_address_before_pairing(self):
        for value in (None, '', 'None', 'null', 12345, b'device', 'bad\nid', 'a'*256):
            usb = types.SimpleNamespace(serial=value, connection_type='USB')
            with self.subTest(kind=type(value).__name__), \
                    patch('pymobiledevice3.usbmux.list_devices', new=AsyncMock(return_value=[usb])), \
                    patch('pymobiledevice3.lockdown.create_using_usbmux', new=AsyncMock(return_value=None)) as opened:
                with self.assertRaises(RuntimeError):
                    asyncio.run(probe.read_states())
                opened.assert_not_called()

    def test_reject_incomplete_firmware_before_using_catalog(self):
        for field in ('ProductType', 'HardwareModel', 'ProductVersion', 'BuildVersion'):
            for value in (None, False, {}, 123, ' ', './secret', 'PRIVATE\nX', '9'*200):
                with self.subTest(field=field, kind=type(value).__name__):
                    with self.assertRaises(RuntimeError) as caught:
                        observe([row()], {field: value})
                    message = core.explain_error(caught.exception)
                    self.assertNotIn('secret', message)
                    self.assertNotIn('PRIVATE', message)
                    self.assertIn('USB', message)

    def test_missing_and_malformed_rows_are_distinct(self):
        for values in (None, []):
            self.assertEqual(observe(values), [])
        for values in ({}, '', False, ['private'], [row()] * 3):
            with self.subTest(kind=type(values).__name__):
                with self.assertRaises(RuntimeError) as caught:
                    observe(values)
                self.assertNotIn('private', str(caught.exception))
                self.assertIn('SIM', str(caught.exception))

    def test_new_build_and_rapid_responses(self):
        for build in ('24D5036h', '24C69', '25A101', '22H124'):
            line, = observe([row()], dict(ProductVersion='28.0', ProductType='iPhone20,3',
                                           HardwareModel='V999AP', BuildVersion=build))
            self.assertEqual((line['build'],line['product']), (build,'iPhone20,3'))


class DeviceContinuity(unittest.TestCase):
    base = dict(udid="example-reader", product="iPhone18,1", hardware="V53AP",
                version="27.3", build="24C69")

    def test_device_proof_for_older_release(self):
        import hashlib
        older = dict(self.base, version="18.2", build="22C152")
        proof = hashlib.sha256(b'example-reader\0iPhone18,1\0V53AP').hexdigest()
        self.assertEqual(core.device_proof(older), proof)
        self.assertEqual(core.device_proof(self.base), proof)
        self.assertEqual(core.recovery_owner({})[0], 'legacy')
        self.assertEqual(core.recovery_owner(dict(device=older))[0], 'valid')
        with self.assertRaises(core.BuildError):
            core._require_same_device(older, self.base)
        core._require_same_device(self.base, dict(self.base))

    def test_invalid_cached_identity_is_never_an_owner(self):
        from gui_backend import firmware_identity
        self.assertEqual(core.recovery_owner(dict(device=None))[0], 'damaged')
        for field in self.base:
            for value in (None, '', 'None', True, 24, {}, '   ', '../private', 'a\x00b'):
                other = dict(self.base, **{field:value})
                self.assertFalse(firmware_identity(other))
                if field in ('udid','product','hardware'):
                    self.assertFalse(core.device_proof(other))
                    self.assertEqual(core.recovery_owner(dict(device=other))[0], 'damaged')

    def test_matching_partial_records_are_not_a_transfer_target(self):
        for field in self.base:
            partial = dict(self.base)
            del partial[field]
            for old, fresh in ((partial, partial), (partial, self.base), (self.base,partial)):
                with self.assertRaises(core.BuildError):
                    core._require_same_device(old, fresh)

class OperatorMetadata(unittest.TestCase):
    def test_bad_values_are_not_repeated_or_selected(self):
        examples = dict(CFBundleIdentifier=[None, 'com.apple.', 'com.apple.'+SIM_A[0], 'com.apple.A..B',
                                            'com.apple.a\nline', 'com.apple.'+'x'*180, {'leak': 1}],
                        CFBundleVersion=['0.0', '00', '73.\n0', '73.'+SIM_A[0], None, {'leak': 1}],
                        MCC=[SIM_A[0], None, '25'], MNC=['private', '', None, 1234])
        for field, variants in examples.items():
            for value in variants:
                with self.subTest(field=field, kind=type(value).__name__):
                    line, = observe([row() | {field:value}])
                    self.assertFalse(core.valid_line(line))
                    text = core.line_label(line) + core.line_status(line)
                    for token in (SIM_A[0], 'private', 'leak', 'None', '\n'):
                        self.assertNotIn(token, text)

    def test_apple_default_is_a_real_file_name(self):
        line, = observe([row() | {'CFBundleIdentifier':'com.apple.Unknown'}])
        self.assertTrue(core.valid_line(line))
        self.assertEqual(core.carrier_name(line), 'Unknown')
        self.assertEqual(line['bundle_version'], '73.0')

    def test_numeric_codes_and_empty_slot(self):
        left, right = observe([row(mcc=250, mnc=2), {'Slot':'kTwo'}])
        self.assertTrue(core.valid_line(left))
        self.assertEqual((left['mcc'], left['mnc']), ('250', '02'))
        self.assertFalse(right['conflict'])
        self.assertFalse(core.valid_line(right))


class ProfileReceipts(unittest.TestCase):
    def test_same_profile_rules_before_and_after_storing(self):
        state,=observe([row()])
        offer=dict(selector_sha256=core.selector_digest(state),format=1,attempt="test",status=core.BINDING_PENDING,
                   phase=core.VERIFIED_PHASE)
        ids=['com.apple.', 'com.apple...x', 'com.apple.X/../Y', 'com.apple.private\ninvalid',
             'com.apple.'+SIM_A[1], 'com.apple.'+'A'*141, 'com.apple.X.']
        versions=['0.0', '１.２', 123, '0', '73.\n', '74.'+'9'*5000, '73..8', '73.0/1', '98.7.6.5.4.3.2.1', '75.0 '+SIM_A[0]]
        for identifier,version in [(s,'73.0') for s in ids]+[('com.apple.Tele2_ru',v) for v in versions]:
            profile=dict(bundle_identifier=identifier,bundle_version=version)
            with self.subTest(idLength=len(identifier),versionLength=len(str(version))):
                with patch.object(core,'read_private_receipt',return_value=dict(offer,original=profile)):
                    with self.assertRaises(core.BuildError):
                        core.load_baseline(state)
                for field,reader in [('identity',core.load_binding),('live_before',core.load_binding),
                                     ('observed',core.load_verified_evidence)]:
                    with patch.object(core,'_binding_json',return_value=offer|{field:profile}):
                        with self.assertRaises(core.BindingRecordError):
                            reader(state)

    def test_real_name_and_older_receipts(self):
        for name in ('Unknown','Tele2_ru','1and1_de','Carrier+2','MobiCom_mn'):
            data=dict(bundle_identifier='com.apple.'+name,bundle_version='73.0.1')
            self.assertTrue(core.valid_original_identity(data))
            self.assertTrue(core._identity_ok(data))


class ModelBoard(unittest.TestCase):
    family = {'families': [dict(products=['iPhone18,1','iPhone18,2'], hardwares=['V53AP','V54AP'])]}

    def test_sibling_board_cannot_stand_in(self):
        swapped = dict(product='iPhone18,1', hardware='V54AP', version='27.3')
        self.assertIsNone(core.matching_family(self.family, swapped))
        with self.assertRaises(core.BuildError):
            core.require_model(swapped)

    def test_unknown_model_with_known_board_is_not_its_sibling(self):
        unknown = dict(product='iPhone120,1', hardware='V53AP', version='28.0', build='25A123')
        self.assertIsNone(core.matching_family(self.family, unknown))
        core.require_model(unknown, read_only=True)
        with self.assertRaises(core.BuildError), patch.object(core, '_cdn_integration', return_value=None):
            core.require_supported_ios(unknown)

    def test_ambiguous_or_malformed_catalog(self):
        current = dict(product='iPhone18,1', hardware='v53ap')
        family, = self.family['families']
        self.assertIs(core.matching_family(self.family, current), family)
        for catalog in [[family, family], [dict(family, hardwares=['V53AP'])],
                        [dict(family, hardwares=['V54AP','V53AP'])]]:
            self.assertIsNone(core.matching_family({'families': catalog}, current))

    def test_full_phone_matrix(self):
        from carrier_cdn import reference
        from device_art import MODELS
        phones = {k:v for k,v in reference._PEERS if k.startswith('iPhone')}
        self.assertGreaterEqual(len(phones), 31)
        self.assertEqual(set(phones), {k for k in MODELS if k.startswith('iPhone')})
        with patch.object(core, '_cdn_integration', return_value=None):
            for name, board in phones.items():
                core.require_supported_ios(dict(product=name, hardware=board.swapcase(),
                                                version='28.2', build='25C77'))
                for other in phones.values():
                    if board != other:
                        with self.assertRaises(core.BuildError):
                            core.require_model(dict(product=name, hardware=other))


class DuplicateReports(unittest.TestCase):
    def test_conflicting_card_names_in_one_record(self):
        alt = 'IntegratedCircuitCardIdentifier'
        for layer in ('row','root','second'):
            for other in (SIM_A[1], SIM_A[1]+'F', SIM_B[1]):
                values = {probe.IMSI_KEY:SIM_A[0], probe.ICCID_KEY:SIM_A[1], alt:other}
                slot = 'kTwo' if layer=='second' else 'kOne'
                if layer=='row':
                    a, = observe([row() | values])
                else:
                    suffix = '2' if layer=='second' else ''
                    a, = observe([row(slot,pair=None)],{k+suffix:v for k,v in values.items()})
                self.assertEqual(core.valid_line(a), other != SIM_B[1])
                if other==SIM_B[1]:
                    self.assertTrue(a['conflict'])
                    self.assertFalse(any(number in core.line_status(a) for number in SIM_A+SIM_B))

    def test_mismatch_and_numeric_subscriber_cannot_authorize_write(self):
        for pair in (SIM_B, (int(SIM_A[0]),SIM_A[1]), (SIM_A[0],int(SIM_A[1]))):
            line, = observe([row(pair=pair)])
            self.assertFalse(core.valid_line(line))
            self.assertTrue(line['conflict'])
        line, = observe([row(pair=(SIM_A[0],''))], {probe.IMSI_KEY:SIM_A[0],
                                                   'IntegratedCircuitCardIdentifier':SIM_A[1]})
        self.assertTrue(core.valid_line(line))

    def test_partial_or_mismatched_subscriber_sharing_one_card(self):
        for imsi in ('', SIM_A[0], SIM_B[0]):
            for order in (False, True):
                with self.subTest(missing=not imsi, reversed=order):
                    pair = (imsi, SIM_A[1]+'F')
                    rows = [row(), row('kTwo', pair=pair)]
                    lines = observe(rows[::-1] if order else rows)
                    for line in lines:
                        self.assertFalse(core.valid_line(line))
                        self.assertEqual(line['conflict_reason'], 'duplicate')
                        self.assertFalse(line['iccid'] or line['imsi'] or line['gid1'])
                        self.assertNotIn(SIM_A[1], core.line_status(line))

    def test_independent_cards_or_no_card(self):
        for pair in [(SIM_A[0], SIM_B[1]), ('', ''), None]:
            a, b = observe([row(), row('kTwo', pair=pair)])
            self.assertTrue(core.valid_line(a))
            self.assertFalse(b['conflict'])
            self.assertEqual(core.valid_line(b), bool(pair and all(pair)))

    def test_conflicting_card_supplied_by_root_only(self):
        rows = [dict(row(), GID1='1234'), row('kTwo', mnc='20', pair=None)]
        lines = observe(rows, {probe.IMSI_KEY+'2': SIM_B[0], probe.ICCID_KEY+'2': SIM_A[1]})
        self.assertTrue(all(x['conflict'] and not x['gid1'] for x in lines))


class HostNetwork(unittest.TestCase):
    def test_tmobile_display_never_becomes_a_voice_offer(self):
        import gui_backend
        with patch.object(core,"load_catalog",return_value={}):
            engine=gui_backend.Engine(core)
        for profile in ("Unknown","Tele2_ru","MobiCom_mn","TMobile_US"):
            line=dict(slot="kOne",mcc="250",mnc="62",bundle_version="73.0",
                      bundle_identifier="com.apple."+profile,product="iPhone14,2")
            with self.subTest(profile=profile):
                self.assertEqual(core.operator_name(line),"Т-Банк Мобайл")
                self.assertEqual(engine.device_view(dict(lines=[line]))['lines']['kOne']['operator'],"Т-Банк Мобайл")
                self.assertFalse(core.recommended_rows([{"identifier":"com.apple.MTN_cy","version":"73.0"}],line))
                self.assertIsNone(core.operator_name(dict(line,conflict=True)))
                self.assertIsNone(core.operator_name(dict(line,mnc="062")))
                self.assertIsNone(core.operator_name(dict(line,mcc="257")))
                self.assertIsNone(core.operator_name(dict(line,mcc="310",mnc="260")))
                self.assertEqual(core.operator_name(dict(line,mnc="20")),"T2")
                self.assertEqual(core.operator_name(dict(line,mnc="20",gid1="FA3207")),"СберМобайл")

    def test_unrelated_root_values_do_not_rename_the_active_line(self):
        primary = row(mnc='20',pair=SIM_B)
        root = {probe.IMSI_KEY: SIM_A[0], probe.ICCID_KEY: SIM_A[1], 'GID1': 'FA3207'}
        for stale in (root, {probe.ICCID_KEY:SIM_A[1],'GID1':'FA3207'}):
            line, = observe([primary], stale)
            self.assertTrue(core.valid_line(line))
            self.assertEqual(core.operator_name(line), 'T2')
        line, = observe([primary], {probe.IMSI_KEY:SIM_B[0],probe.ICCID_KEY:SIM_B[1], 'GID1':'FA3207'})
        self.assertEqual(core.operator_name(line),'СберМобайл')

    aliases = {
        '25002': 'MegaFon_ru.bundle', '25020': 'Tele2_ru.bundle',
        '25002_ID-8970111': 'MegaFon_Yota_ru.bundle',
        '25020_GID1-FA3207': 'Tele2_Sberbank_ru.bundle',
    }

    def test_mobile_virtual_network(self):
        examples = [
            (dict(mnc=2, iccid='8970111' + '1'*12), 'Yota', 'MegaFon_Yota_ru'),
            (dict(mnc='20', gid1='FA3207'), 'СберМобайл', 'Tele2_Sberbank_ru'),
            (dict(mnc='20', gid1='FA32'), 'T2', 'Tele2_ru'),
            (dict(mnc='02', iccid='8970111'), 'МегаФон', 'MegaFon_ru'),
            (dict(mnc='02', gid1='FA3207'), 'МегаФон', 'MegaFon_ru'),
        ]
        data = dict(profiles=dict.fromkeys(self.aliases.values(), {}), resolved_aliases=self.aliases)
        for sample, operator, profile in examples:
            line = dict(sample, mcc='250', product='iPhone18,1', bundle_identifier='com.apple.MTN_cy')
            with self.subTest(target=profile):
                self.assertEqual(core.operator_name(line), operator)
                self.assertEqual(index.native_bundle(data, line), profile+'.bundle')

    def test_tablet_without_special_profiles_and_ambiguous_names(self):
        data = dict(profiles={'MegaFon_ru.bundle': {}}, resolved_aliases={'25002':'MegaFon_ru.bundle'})
        line = dict(mcc='250', mnc='02', product='iPad13,2', iccid='8970111'+'1'*12)
        self.assertEqual(index.native_bundle(data, line), 'MegaFon_ru.bundle')
        self.assertEqual(core.recommended_rows([], line), [])
        self.assertEqual(core.operator_name(dict(mcc='250', mnc='50')), 'СберМобайл')
        self.assertIsNone(core.operator_name(dict(mcc='250', mnc='020')))
        self.assertIsNone(core.operator_name(dict(mcc='250', mnc='2'*5000)))
        self.assertEqual(core.operator_name(dict(mcc='257', mnc=2)), 'МТС BY')

    def test_same_network_has_no_matching_id_in_older_catalog(self):
        line = dict(mcc='250', mnc='20', gid1='FA3207', product='iPhone18,1')
        for aliases in ({}, {'25020_GID1-FA3207':'Unrelated.bundle'}):
            data = dict(profiles=dict.fromkeys([*self.aliases.values(), 'Unrelated.bundle'], {}),
                        resolved_aliases={'25020':'Tele2_ru.bundle', **aliases})
            self.assertEqual(index.native_bundle(data, line), 'Tele2_ru.bundle')

    def test_second_line_never_borrows_a_stale_shared_code(self):
        second = row('kTwo', mnc='20', pair=SIM_B)
        line, = observe([second], {'GID1': 'FA3207'})
        self.assertEqual(core.operator_name(line), 'T2')
        line, = observe([dict(second, GID1=bytes.fromhex('fa3207'))])
        self.assertEqual(core.operator_name(line), 'СберМобайл')


class VariantRanking(unittest.TestCase):
    def test_exact_firmware_copy_for_another_board_cannot_hide_supported_variant(self):
        from unittest.mock import Mock,MagicMock
        older=dict(identifier='com.apple.Case',label='Case 68.0',path='old/Case.bundle',
                   source_priority=10,version='68.0',ios='26.3',key='included')
        data=dict(families=[],root_ios={'older/':'26.3','current/':'27.2'})
        context=dict(product='iPhone18,1',hardware='V53AP',version='27.3')
        dynamic=dict(older,path='cdn/new',source_priority=50,primary_release=True,
                     compatibility_score=index.OTHER_BOARD,ios='27.3',key='cdn-test')
        cdn=Mock()
        cdn.dynamic_profiles.return_value=[dynamic]
        with patch.object(core,'_all_profile_sources',return_value=[older]), \
             patch.object(core,'_cdn_integration',return_value=cdn), \
             patch.object(core,'bundle_path',return_value=MagicMock()), \
             patch.object(core,'profile_compatibility',return_value=(index.EXACT,'точно')):
            result,all_rows=core.profile_inventory(data,None,context)
            self.assertEqual([x['path'] for x in core.offered_profiles(result)],['old/Case.bundle'])
            self.assertEqual(all_rows,[dynamic])
            dynamic['compatibility_score']=index.COMMON
            result,all_rows=core.profile_inventory(data,None,context)
            self.assertEqual(core.offered_profiles(result),[dynamic])

    def test_unknown_compatibility_does_not_make_an_offer(self):
        for value in (None,True,False,0,50,100,'400',400.0,-2,999):
            with self.subTest(value=value):
                self.assertFalse(core.is_suitable(dict(compatibility_score=value)))
        for value in (150,300,400):
            self.assertTrue(core.is_suitable(dict(compatibility_score=value)))


class SpeechDetails(unittest.TestCase):
    def test_receive_modes_and_repeated_payloads(self):
        from profile_info import evs_modes,describe
        def evs(recv):
            return dict(EncodingName='EVS',bw='nb-swb',br='5.9-24.4',**{'ch-aw-recv':recv})
        media={'99':{'EncodingName':'AMR-WB'},'101':dict(EncodingName='evs'),
               '118':[evs(i) for i in ('0',0,2,'3',5,7,-1)]}
        data=dict(IMSConfig=dict(Media=dict(AudioCodecs=media,EVSHardBwLimit='nb-swb')))
        result=evs_modes(data)
        self.assertEqual(len(result),7)
        self.assertEqual({r['receive'] for r in result},{None,'0','-1','2','3','5','7'})
        self.assertIn(dict(band='nb-swb',rate='5.9-24.4',receive='0'),result)
        self.assertIn(dict(band=None,rate=None,receive=None),result)
        self.assertEqual(dict(describe(data))['EVS'],'До SWB')

    def test_voice_does_not_export_other_codec_fields_or_unbounded_strings(self):
        from profile_info import evs_modes,audio_evs
        record={'EncodingName':'EVS','bw':'ftp://private','br':'70000000142','ch-aw-recv':True,
                'token':'private'}
        result=evs_modes(dict(IMSConfig=dict(Media=dict(AudioCodecs=[record]))))
        self.assertEqual(result,[dict(band='?',rate='?',receive='?')])
        self.assertEqual(evs_modes({'Other':record}),[])
        array=[]
        array.append(array)
        self.assertFalse(audio_evs(array))
        self.assertFalse(audio_evs([[]]*100000))

    def test_summary_and_download_expose_the_same_safe_speech_details(self):
        import cs_packages
        from carrier_cdn import catalog_facts
        media={'106':{'EncodingName':'EVS','bw':'nb-swb','br':'5.9-24.4','ch-aw-recv':'2'}}
        settings=dict(IMSConfig=dict(Media=dict(AudioCodecs=media)))
        files={'carrier.plist':plistlib.dumps({'Show5GSwitch':False}),
               'overrides_V53.plist':plistlib.dumps(settings)}
        group={}
        name='Example.bundle'
        row=dict(path='test',identifier='com.apple.Example',version='74.0')
        catalog_facts.collect(group,name,row,files,'V53AP',b'digest','iPhone18,1')
        preview=group[name][3]
        home=Path(self.enterContext(tempfile.TemporaryDirectory()))
        for key,data in files.items():(home/key).write_bytes(data)
        self.addCleanup(core.bundle_settings.cache_clear)
        with patch.object(core,'bundle_path',return_value=home):
            ready=cs_packages.settings(row,dict(hardware='V53AP'),True)
            mismatch=cs_packages.settings(row,dict(hardware='V52AP'),True)
        with patch.object(catalog_facts,'get',return_value=preview):
            first=cs_packages.display(row,'Не загружен')
        second=cs_packages.display(row,'В комплекте',ready[0],evidence=ready[2])
        self.assertEqual(first['voiceModes'],second['voiceModes'])
        self.assertEqual(first['voiceModes'][0]['receive'],'2')
        self.assertEqual(first['features'],second['features'])
        self.assertEqual(len(first['features']),31)
        self.assertEqual(set(first['deviceEvidence']),{'list','scope','exact','conditions'})
        self.assertFalse(cs_packages.display(row,'Ошибка проверки',evidence=ready[2]).get('voiceModes'))
        self.assertFalse(cs_packages.display(row,'В комплекте',evidence=mismatch[2]).get('voiceModes'))


class ProfileBoards(unittest.TestCase):
    def test_device_evidence_comes_from_the_same_settings_bytes(self):
        from carrier_semantics import device_evidence
        files={'carrier.plist':plistlib.dumps({'Show5GSwitch':False})}
        self.assertEqual(device_evidence(files,'V53AP')['list'],'none')
        files['supported_devices.plist']=plistlib.dumps(dict(SupportedDevicesExactMatch=['D63','V53AP'],
                          SupportedSIMOverrides={'not-public':{'SupportedDevices':['V57']}}))
        files['overrides_V53_V54.plist']=plistlib.dumps({'Show5GSwitch':True})
        for hw,listed,scope in [('V53','listed','board'),('V54AP','outside','board'),
                                ('D63AP','listed','other'),('V57','outside','other')]:
            info=device_evidence(files,hw)
            self.assertEqual(info,dict(list=listed,scope=scope,exact=True,conditions=True))
            self.assertNotIn('not-public',str(info))
        files['supported_devices.plist']=plistlib.dumps({'SupportedDevices':['iPhone18,1']})
        self.assertEqual(device_evidence(files,'V53AP','iPhone18,1')['list'],'listed')
        self.assertEqual(device_evidence(files,'V53AP')['list'],'unknown')
        files['supported_devices.plist']=b'bad'
        self.assertEqual(device_evidence(files,'V53AP')['list'],'unknown')

    def test_facts_stay_tied_to_checked_files(self):
        root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        path=root/'carrier.plist'
        path.write_bytes(plistlib.dumps({'Show5GSwitch':True}))
        self.addCleanup(core.bundle_settings.cache_clear)
        with patch.object(core,'bundle_path',return_value=root):
            settings,evidence=core.profile_snapshot(str(root),'V53')
            self.assertEqual(evidence['list'],'none')
            self.assertIs(core.bundle_settings(str(root),'V53'),settings)
            (root/'supported_devices.plist').write_bytes(plistlib.dumps({'SupportedDevicesExactMatch':['D63']}))
            self.assertEqual(core.profile_snapshot(str(root),'V53')[1],evidence)
            core.bundle_settings.cache_clear()
            self.assertEqual(core.profile_snapshot(str(root),'V53')[1]['list'],'outside')

    def test_one_merge_rule_for_preview_downloaded_and_update_check(self):
        from carrier_semantics import effective_settings
        from carrier_cdn import catalog_facts
        from profile_info import describe
        root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        files={'carrier.plist':dict(IMSConfig=dict(a=1),Show5GSwitch=False),
               'overrides_V53_V54.plist':dict(IMSConfig=dict(b=2),GlobalMVNO=True),
               'overrides_V53_V57.plist':dict(IMSConfig=dict(c=3),Show5GSwitch=True),
               'overrides_V53AP_V58AP.plist':dict(IMSConfig=dict(x=4)),
               'overrides_V530.plist':dict(IMSConfig=dict(d=5),GlobalMVNO=False)}
        files={name:plistlib.dumps(values) for name,values in files.items()}
        for name,value in files.items():(root/name).write_bytes(value)
        expected=dict(IMSConfig=dict(a=1,b=2,c=3,x=4),Show5GSwitch=True,GlobalMVNO=True)
        self.addCleanup(core.bundle_settings.cache_clear)
        with patch.object(core,'bundle_path',return_value=root):
            self.assertEqual(effective_settings(root,'V53AP'),expected)
            self.assertEqual(core.bundle_settings(str(root),'v53'),expected)
            self.assertEqual(core.bundle_settings(str(root),'V53AP'),expected)
            summary,global_mvno=catalog_facts.summarize(files,'V53AP')
            self.assertTrue(global_mvno)
            self.assertEqual(dict(summary),dict(describe(expected)))
            self.assertNotIn('GlobalMVNO',core.bundle_settings(str(root),'V52'))

    def test_invalid_overlay_does_not_leave_base_settings_visible(self):
        from carrier_semantics import effective_settings
        root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        (root/'carrier.plist').write_bytes(plistlib.dumps({'Show5GSwitch':True}))
        (root/'overrides_V53.plist').write_bytes(plistlib.dumps(['unusable']))
        with self.assertRaises(ValueError):
            effective_settings(root,'V53AP')

    def test_folder_replaced_during_one_session(self):
        mobile = dict(hardware='V53AP',product='iPhone18,1')
        root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        path=root/'supported_devices.plist'
        path.write_bytes(plistlib.dumps({'SupportedDevicesExactMatch':['D63']}))
        self.assertEqual(core.profile_compatibility(root,mobile)[0],150)
        path.write_bytes(plistlib.dumps({'SupportedDevicesExactMatch':['V53']}))
        self.assertEqual(core.profile_compatibility(root,mobile)[0],300)
        other=root/'overrides_D63.plist'
        other.write_bytes(plistlib.dumps({}))
        self.assertEqual(core.profile_compatibility(root,mobile)[0],50)
        other.rename(root/'overrides_V53.plist')
        self.assertEqual(core.profile_compatibility(root,mobile)[0],400)

    def test_unsupported_is_not_supported(self):
        root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        path=root/'supported_devices.plist'
        path.write_bytes(plistlib.dumps(dict(UnsupportedDevices=['V53'],SupportedDevicesExactMatch=['D63'],
            SupportedSIMOverrides={'example':{'SupportedDevices':['V53']}})))
        self.assertEqual(core._supported_devices(root),{'D63'})

    def test_bad_device_lists_do_not_become_a_positive_match(self):
        root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        path=root/'supported_devices.plist'
        for raw in [[],dict(SupportedDevicesExactMatch=[True]),
                    dict(SupportedDevicesExactMatch=['v53',{}]),dict(SupportedDevices=' '),
                    dict(SupportedDevicesExactMatch=['0'*200]),dict(SupportedDevices=['D53']*5000)]:
            path.write_bytes(plistlib.dumps(raw))
            with self.subTest(case=str(raw)[:42]),self.assertRaises(core.BuildError):
                core._supported_devices(root)
        os.link(path,root/'copy')
        with self.assertRaises(core.BuildError):
            core._supported_devices(root)

    def test_explicit_overlay_wins_over_the_advisory_list(self):
        mobile = dict(hardware='V53AP',product='iPhone18,1')
        examples=[
            ([],[],300), ([],['V53AP'],300), ([],['iPhone18,1'],300),([],['D63AP'],150),
            (['D63_D64'],['V53AP'],50), (['D63_D64'],['iPhone18,1'],50),
            (['V53AP_V54AP'],[],400), (['V53_V54','D63'],['D63'],400),
            (['V530_V54'],['V530'],50),(['V53g'],['V53AP'],50),
        ]
        for groups,devices,score in examples:
            with self.subTest(groups=groups,devices=devices),tempfile.TemporaryDirectory() as home:
                root=Path(home)
                for group in groups:
                    (root/('overrides_'+group+'.plist')).write_bytes(plistlib.dumps({}))
                if devices:
                    (root/'supported_devices.plist').write_bytes(plistlib.dumps({'SupportedDevicesExactMatch':devices}))
                row=dict(override_groups=groups,supported_devices=devices)
                cached=core.profile_compatibility(root,mobile)
                advertised=index.compatibility(row,mobile)
                self.assertEqual((score,score),(cached[0],advertised[0]))
                self.assertEqual(cached[1],advertised[1])
                self.assertEqual(core.is_suitable(dict(compatibility_score=score)),score!=50)

    def test_empty_hardware_is_not_a_board(self):
        for value in (None, '', 'AP', 'N/A', False):
            with self.subTest(value=value):
                self.assertEqual(index.compatibility({},dict(hardware=value))[0],index.OTHER_BOARD)


class NativeProfile(unittest.TestCase):
    def test_device_view_does_not_restore_host_after_a_conflict(self):
        import gui_backend
        with patch.object(core,"load_catalog",return_value={}):
            engine = gui_backend.Engine(core)
        for country, network in [('250','20'), ('250','02'), ('257','02')]:
            broken = dict(slot='kOne',mcc=country,mnc=network,conflict=True,gid1='FA3207')
            view = engine.device_view(dict(lines=[broken]))
            self.assertEqual(view['lines']['kOne']['operator'],'Оператор не определён')
            self.assertFalse(view['lines']['kOne']['usable'])
        line = dict(slot='kTwo',mcc='250',mnc='20',gid1='FA3207')
        self.assertEqual(engine.device_view(dict(lines=[line]))['lines']['kTwo']['operator'],'СберМобайл')

    def test_conflicted_identity_never_suggests_a_host_operator(self):
        broken=dict(mcc='250',mnc='20',gid1='FA3207',conflict=True)
        data=dict(profiles={'Tele2_ru.bundle':{}},numeric_aliases={'25020':'Tele2_ru.bundle'})
        with patch.object(core,'_cdn_integration') as provider:
            provider.return_value.dynamic_native_profile.return_value={'identifier':'wrong'}
            results=[core.operator_name(broken),index.native_bundle(data,broken),
                     core.native_profile({},broken)]
        self.assertEqual(results,[None,None,None])

    def test_conflicting_index_data_cannot_choose_one_operator(self):
        line=dict(mcc='250',mnc='02')
        target='MegaFon_ru.bundle'
        resolved={'25002':target}
        data=dict(profiles={target:{},'Other.bundle':{}},resolved_aliases=resolved,numeric_aliases=resolved)
        self.assertEqual(index.native_bundle(data,line),target)
        for changed in [dict(numeric_aliases={'25002':'Other.bundle'}),dict(numeric_aliases={'25002':[]}),
                        dict(resolved_aliases={'25002':23}),dict(resolved_aliases={'25002':'missing'}),
                        dict(profiles={target:None}),dict(profiles={target:{'bundle':'Other.bundle'}})]:
            with self.subTest(case=changed):
                self.assertIsNone(index.native_bundle(dict(data,**changed),line))

    def test_numeric_code_retains_its_width(self):
        names = {'25002': 'A.bundle', '25020': 'B.bundle', '250020': 'C.bundle'}
        for key in ('aliases', 'resolved_aliases', 'numeric_aliases'):
            data = {'profiles': dict.fromkeys(names.values(), {}), key: names}
            for mnc, want in [('2', 'A.bundle'), ('20', 'B.bundle'), ('020', 'C.bundle'),
                              ('0', None), ('02', 'A.bundle'), ('', None)]:
                self.assertEqual(index.native_bundle(data, dict(mcc='250', mnc=mnc)), want)

    def test_missing_native_does_not_inherit_alternate_network(self):
        for code, extra in [('20', '250020'), ('2', '250002'), ('02', '250002')]:
            with self.subTest(code=code):
                line = dict(mcc='250', mnc=code)
                data = dict(profiles={'Other.bundle': {}}, numeric_aliases={extra: 'Other.bundle'})
                self.assertIsNone(index.native_bundle(data, line))

    def test_embedded_catalog_obeys_same_rule(self):
        rows = {'250020': [('other', '1', 'A')], '25002': [('ok', '1', 'B')]}
        with patch.object(core, '_cdn_integration', return_value=None), \
             patch.object(core, 'matching_family', return_value={'catalog_root': 'x'}), \
             patch.object(core, '_roots_for_device', return_value=['x']), \
             patch.object(core, '_root_release', return_value=(27,)), \
             patch.object(core, '_native_index', return_value=rows):
            self.assertIsNone(core.native_profile({}, dict(mcc='250', mnc='20')))
            self.assertEqual(core.native_profile({}, dict(mcc='250', mnc=2))['identifier'], 'ok')
            rows['25002'].append(('ambiguous', '1', 'C'))
            self.assertIsNone(core.native_profile({}, dict(mcc='250', mnc=2)))


if __name__ == '__main__':
    unittest.main()
