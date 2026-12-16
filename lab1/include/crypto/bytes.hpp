#pragma once
#include <cstdint>
#include <string>
#include <vector>

namespace crypto {
using Byte = std::uint8_t;
using Bytes = std::vector<Byte>;
using RoundKeys = std::vector<Bytes>;
enum class BitOrder { MostSignificantFirst, LeastSignificantFirst };
// Input is a big-endian byte string. Indexing covers the entire string.
// Output follows table order, packed MSB first; unused low bits are zero.
Bytes permute_bits(const Bytes& input, const std::vector<std::size_t>& table,
                   BitOrder order = BitOrder::MostSignificantFirst, unsigned first_bit = 1);
Bytes xor_bytes(const Bytes& a, const Bytes& b);
Bytes from_hex(const std::string& text);
std::string to_hex(const Bytes& bytes);
Bytes random_bytes(std::size_t size);
}
