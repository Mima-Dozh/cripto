import random

from interfaces import IPadding

class Zeros(IPadding):
    def add(self, input: bytes, block_size: int) -> bytes:
        data_size = len(input)
        return input + bytes([0] * get_padding_size(data_size, block_size))

    def _get_remove_padding_size(self, input: bytes, block_size: int) -> int:
        for i in range(block_size - 1):
            if input[-i - 2] != 0:
                return i + 1
        return 0

class ANSIX923(IPadding):
    def add(self, input: bytes, block_size: int) -> bytes:
        data_size = len(input)
        size = get_padding_size(data_size, block_size)
        return input + bytes([0] * (size-1) + [size])

    def _get_remove_padding_size(self, input: bytes, block_size: int) -> int:
        if input[-1] >= block_size:
            return 0
        for i in range(input[-1]):
            if input[-i-2] != 0:
                return 0
        return input[-1]

class PKCS7(IPadding):
    def add(self, input: bytes, block_size: int) -> bytes:
        data_size = len(input)
        size = get_padding_size(data_size, block_size)
        return input + bytes([size] * size)

    def _get_remove_padding_size(self, input: bytes, block_size: int) -> int:
        if input[-1] >= block_size:
            return 0
        for i in range(input[-1]):
            if input[-i-2] != input[-1]:
                return 0
        return input[-1]

class ISO10126(IPadding):
    def add(self, input: bytes, block_size: int) -> bytes:
        data_size = len(input)
        size = get_padding_size(data_size, block_size)
        padding_list = [random.randint(0, 255) for i in range(size-1)] + [size]
        return input + bytes(padding_list)

    def _get_remove_padding_size(self, input: bytes, block_size: int) -> int:
        if input[-1] >= block_size:
            return 0
        return input[-1]