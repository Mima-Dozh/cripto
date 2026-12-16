#include "crypto/bytes.hpp"
#include <random>
#include <stdexcept>

namespace crypto {
Bytes permute_bits(const Bytes& input, const std::vector<std::size_t>& table,
                   BitOrder order, unsigned first_bit) {
    if (first_bit > 1) throw std::invalid_argument("Bit origin must be 0 or 1");
    if (order != BitOrder::MostSignificantFirst && order != BitOrder::LeastSignificantFirst)
        throw std::invalid_argument("Invalid bit order");
    Bytes result(table.size() / 8 + (table.size() % 8 != 0), 0);
    for (std::size_t i = 0; i < table.size(); ++i) {
        if (table[i] < first_bit || table[i] - first_bit >= input.size() * 8)
            throw std::out_of_range("P-block index outside input");
        auto index = table[i] - first_bit;
        if (order == BitOrder::LeastSignificantFirst) index = input.size() * 8 - 1 - index;
        const auto bit = (input[index / 8] >> (7 - index % 8)) & 1U;
        result[i / 8] |= static_cast<Byte>(bit << (7 - i % 8));
    }
    return result;
}
Bytes xor_bytes(const Bytes& a, const Bytes& b) {
    if (a.size() != b.size()) throw std::invalid_argument("XOR size mismatch");
    Bytes result(a.size());
    for (std::size_t i = 0; i < a.size(); ++i) result[i] = a[i] ^ b[i];
    return result;
}
Bytes from_hex(const std::string& text) {
    if (text.size() % 2) throw std::invalid_argument("Hex string must contain complete bytes");
    auto digit = [](char c) -> unsigned {
        if (c >= '0' && c <= '9') return static_cast<unsigned>(c - '0');
        if (c >= 'a' && c <= 'f') return static_cast<unsigned>(c - 'a' + 10);
        if (c >= 'A' && c <= 'F') return static_cast<unsigned>(c - 'A' + 10);
        throw std::invalid_argument("Invalid hex digit");
    };
    Bytes result;
    for (std::size_t i = 0; i < text.size(); i += 2)
        result.push_back(static_cast<Byte>((digit(text[i]) << 4) | digit(text[i + 1])));
    return result;
}
std::string to_hex(const Bytes& bytes) {
    constexpr char digits[] = "0123456789ABCDEF";
    std::string result;
    result.reserve(bytes.size() * 2);
    for (auto b : bytes) { result += digits[b >> 4]; result += digits[b & 15]; }
    return result;
}
Bytes random_bytes(std::size_t size) {
    std::random_device device;
    std::uniform_int_distribution<unsigned> distribution(0, 255);
    Bytes result(size);
    for (auto& b : result) b = static_cast<Byte>(distribution(device));
    return result;
}
}
