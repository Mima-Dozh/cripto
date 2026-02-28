class IKeyGenerator:
    def __init__(self, key: bytes):
        self.key = key

    def get_rounds_key(self) -> list(bytes):
        pass

class IBlockCipher:
    def get_block_size(self) -> int:
        raise NotImplementedError()

    def encrypt_block(self, input: bytes, key: bytes) -> bytes:
        raise NotImplementedError()

    def decrypt_block(self, input: bytes, key: bytes) -> bytes:
        raise NotImplementedError()

class IPadding:
    def get_padding_size(self, data_size, block_size: int):
        return ((block_size - data_size % block_size) % block_size)

    def add(self, input: bytes, block_size: int) -> bytes:
        raise NotImplementedError()

    def _get_remove_padding_size(self, input: bytes, block_size: int) -> int:
        raise NotImplementedError()

    def remove(self, input: bytes, block_size: int) -> bytes:
        padding_size = self._get_remove_padding_size(input, block_size)
        if not padding_size:
            return input
        return input[:-padding_size - 1]

class ICipher:
    def __init__(self, key_generator: IKeyGenerator, block_cipher: IBlockCipher, padding: IPadding):
        self.key_generator = key_generator
        self.block_cipher = block_cipher
        self.padding = padding

    def encrypt(self, input: bytes, key: bytes) -> bytes:
        raise NotImplementedError()

    def decrypt(self, input: bytes, key: bytes) -> bytes:
        raise NotImplementedError()

