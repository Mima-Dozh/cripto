import multiprocessing

from interfaces import ICipher

class ECB(ICipher):
    def encrypt(self, input: bytes, key: bytes) -> bytes:
        block_size = self.block_cipher.get_block_size()

class CBC(ICipher):
    pass

class PCBC(ICipher):
    pass

class CFB(ICipher):
    pass

class OFB(ICipher):
    pass

class CTR(ICipher):
    pass

class RandomDelta(ICipher):
    pass