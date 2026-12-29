"""Internal outcomes only. A second USB read, outside the transfer, is mandatory."""
from enum import Enum, auto


class WriteResult(Enum):
    CANCELLED = auto()
    UNCHANGED = auto()
    REJECTED = auto()
    UNCERTAIN = auto()
    PROFILE_REPORTED = auto()
    RESET_REPORTED = auto()
