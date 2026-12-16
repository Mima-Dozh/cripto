#pragma once
#include "crypto/cipher.hpp"

namespace crypto {
class DesKeyExpansion final : public IKeyExpansion {
public:
    RoundKeys expand(const Bytes& key) const override;
};
class DesRoundFunction final : public IRoundFunction {
public:
    Bytes transform(const Bytes& block, const Bytes& round_key) const override;
};
class DES final : public ISymmetricCipher {
public:
    DES();
    explicit DES(const Bytes& key);
    void set_key(const Bytes& key) override;
    Bytes encrypt_block(const Bytes& block) const override;
    Bytes decrypt_block(const Bytes& block) const override;
    std::size_t block_size() const noexcept override { return 8; }
private:
    FeistelNetwork network_;
};
}
