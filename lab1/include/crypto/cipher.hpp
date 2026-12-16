#pragma once
#include "crypto/bytes.hpp"
#include <memory>

namespace crypto {
class IKeyExpansion {
public:
    virtual ~IKeyExpansion() = default;
    virtual RoundKeys expand(const Bytes& key) const = 0;
};
class IRoundFunction {
public:
    virtual ~IRoundFunction() = default;
    virtual Bytes transform(const Bytes& block, const Bytes& round_key) const = 0;
};
class ISymmetricCipher {
public:
    virtual ~ISymmetricCipher() = default;
    virtual void set_key(const Bytes& key) = 0;
    virtual Bytes encrypt_block(const Bytes& block) const = 0;
    virtual Bytes decrypt_block(const Bytes& block) const = 0;
    virtual std::size_t block_size() const noexcept = 0;
};

enum class FeistelSide { Right, Left };
class FeistelNetwork : public ISymmetricCipher {
public:
    FeistelNetwork(std::size_t block_size, std::shared_ptr<const IKeyExpansion> expansion,
                   std::shared_ptr<const IRoundFunction> function,
                   FeistelSide side = FeistelSide::Right, bool final_swap = true);
    void set_key(const Bytes& key) override;
    Bytes encrypt_block(const Bytes& block) const override;
    Bytes decrypt_block(const Bytes& block) const override;
    std::size_t block_size() const noexcept override { return block_size_; }
private:
    Bytes process(const Bytes& block, bool decrypt) const;
    std::size_t block_size_;
    std::shared_ptr<const IKeyExpansion> expansion_;
    std::shared_ptr<const IRoundFunction> function_;
    FeistelSide side_;
    bool final_swap_;
    RoundKeys keys_;
};
}
