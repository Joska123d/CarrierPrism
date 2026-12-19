"""Only a DNS name from the actual board. No service discovery or URL fetching."""
from pathlib import Path
import sys
import plistlib
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT / "engine"), str(ROOT / "engine/lib")]
from profile_info import service_host, describe, SERVICE_FIELD, NO_SERVER, HIDDEN_SERVER
from carrier_cdn import catalog_facts


def settings(address):
    return {"CarrierEntitlements": {"ServerAddress": address}}


class ServiceHost(unittest.TestCase):
    def test_domain_only(self):
        for url, hostname in (
            ("HTTPS://Es-TR.Vodafone.COM.TR/issuer?token=redacted#hash", "es-tr.vodafone.com.tr"),
            ("https://ro-prod.entitlement.vodafone.com:4450/secret", "ro-prod.entitlement.vodafone.com"),
            ("http://es.epic.com.cy./", "es.epic.com.cy"),
            ("https://aes.mts.ru", "aes.mts.ru"),
        ):
            with self.subTest(host=hostname), patch("socket.getaddrinfo", side_effect=AssertionError):
                data = dict(describe(settings(url)))
                self.assertEqual(len(data), 31)
                self.assertEqual(data[SERVICE_FIELD], hostname)
                self.assertNotIn(url, str(data))

    def test_not_measured_is_distinct_from_absent(self):
        for example in ({}, None, False):
            self.assertEqual(service_host(example), "Нет данных")
        for example in ({"apns": []}, {"CarrierEntitlements": {}}, {"IMSConfig": {"ServerAddress": "unused"}}):
            self.assertEqual(service_host(example), NO_SERVER)
        self.assertEqual(service_host({"CarrierEntitlements": []}), HIDDEN_SERVER)

    def test_private_or_ambiguous_values(self):
        for address in ("", None, [], {}, 1, "example.com", "//example.com",
                        "https://user:pass@server.example.com/path", "http://bad\\@evil.test",
                        "https://good.com\n.evil.com", "https://fоо.ru", "https://x..example",
                        "https://1.2.3.4", "https://[::1]", "https://localhost", "https://[",
                        "https://es.ex:65536", "https://es.ex:", "https://es.ex:0", "file:///test",
                        "https://fake.123456789012345.test", "https://%00.example.com",
                        "https://xn--bad.ex", "https://0123456701234567.example.com",
                        "https://a.ex/" + "a" * 2048):
            with self.subTest(address=str(address)[:25]):
                self.assertEqual(service_host(settings(address)), HIDDEN_SERVER)

    def test_board_specific_name(self):
        data = {"carrier.plist": plistlib.dumps(settings("https://base.example.com")),
                "overrides_D93_D94.plist": plistlib.dumps(settings("https://other.example.com/secret"))}
        for board, host in [("D94AP", "other.example.com"), ("V53AP", "base.example.com")]:
            features, _ = catalog_facts.summarize(data, board)
            self.assertEqual(dict(features)[SERVICE_FIELD], host)


if __name__ == "__main__":
    unittest.main(verbosity=2)
