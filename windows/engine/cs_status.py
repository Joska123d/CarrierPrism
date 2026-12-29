"""Public wording for incomplete catalogs. Never forward a URL, response body or exception chain."""
from carrier_cdn.errors import source_problem as source_problem


def exclusions(idx):
    if not idx:return []
    return sorted(n.removesuffix(".bundle") for n,reason in idx.get("excluded",{}).items()
                  if reason=="unsupported_resource")
