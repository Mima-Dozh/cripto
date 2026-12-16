#pragma once
#include "crypto/des.hpp"

namespace crypto {
class DealKeyExpansion final : public IKeyExpansion {
public:
    RoundKeys expand(const Bytes& key) const override;
};
// Adapter: a complete DES encryption becomes the Feistel round function.
class DesRoundAdapter final : public IRoundFunction {
public:
    Bytes transform(const Bytes& block, const Bytes& round_key) const override;
};
class DEAL final : public ISymmetricCipher {
public:
    DEAL();
    explicit DEAL(const Bytes& key);
    void set_key(const Bytes& key) override;
    Bytes encrypt_block(const Bytes& block) const override;
    Bytes decrypt_block(const Bytes& block) const override;
    std::size_t block_size() const noexcept override { return 16; }
private:
    FeistelNetwork network_;
};
}
