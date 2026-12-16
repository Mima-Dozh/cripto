#include "crypto/deal.hpp"
#include <stdexcept>

namespace crypto {
RoundKeys DealKeyExpansion::expand(const Bytes& key) const {
    if (key.size() != 16 && key.size() != 24 && key.size() != 32)
        throw std::invalid_argument("DEAL requires a 16-, 24- or 32-byte key");
    const std::size_t parts = key.size() / 8;
    const std::size_t rounds = parts == 4 ? 8 : 6;
    DES fixed(from_hex("0123456789ABCDEF"));
    Bytes previous(8, 0);
    RoundKeys result;
    for (std::size_t i = 0; i < rounds; ++i) {
        const auto start = key.begin() + static_cast<std::ptrdiff_t>((i % parts) * 8);
        auto input = xor_bytes(Bytes(start, start + 8), previous);
        // Successive one-bit constants: <1>, <2>, <3>, <4>, MSB first.
        if (i >= parts) input[0] ^= static_cast<Byte>(0x80U >> (i - parts));
        previous = fixed.encrypt_block(input);
        result.push_back(previous);
    }
    return result;
}
Bytes DesRoundAdapter::transform(const Bytes& block, const Bytes& key) const {
    return DES(key).encrypt_block(block);
}
DEAL::DEAL() : network_(16, std::make_shared<DealKeyExpansion>(),
    std::make_shared<DesRoundAdapter>(), FeistelSide::Left, false) {}
DEAL::DEAL(const Bytes& key) : DEAL() { set_key(key); }
void DEAL::set_key(const Bytes& key) { network_.set_key(key); }
Bytes DEAL::encrypt_block(const Bytes& block) const { return network_.encrypt_block(block); }
Bytes DEAL::decrypt_block(const Bytes& block) const { return network_.decrypt_block(block); }
}
