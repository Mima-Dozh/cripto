#include "crypto/cipher.hpp"
#include <stdexcept>
#include <utility>

namespace crypto {
FeistelNetwork::FeistelNetwork(std::size_t size, std::shared_ptr<const IKeyExpansion> expansion,
                               std::shared_ptr<const IRoundFunction> function,
                               FeistelSide side, bool final_swap)
    : block_size_(size), expansion_(std::move(expansion)), function_(std::move(function)),
      side_(side), final_swap_(final_swap) {
    if (!size || size % 2 || !expansion_ || !function_)
        throw std::invalid_argument("Invalid Feistel configuration");
    if (side != FeistelSide::Left && side != FeistelSide::Right)
        throw std::invalid_argument("Invalid Feistel side");
}
void FeistelNetwork::set_key(const Bytes& key) {
    auto keys = expansion_->expand(key);
    if (keys.empty()) throw std::invalid_argument("Empty round key schedule");
    keys_ = std::move(keys);
}
Bytes FeistelNetwork::process(const Bytes& block, bool decrypt) const {
    if (block.size() != block_size_) throw std::invalid_argument("Invalid block size");
    if (keys_.empty()) throw std::logic_error("Key has not been set");
    auto middle = block.begin() + static_cast<std::ptrdiff_t>(block_size_ / 2);
    Bytes left(block.begin(), middle), right(middle, block.end());
    if (decrypt && final_swap_) left.swap(right);
    for (std::size_t i = 0; i < keys_.size(); ++i) {
        const auto& key = keys_[decrypt ? keys_.size() - 1 - i : i];
        // Inverse of a right-input round is a left-input round, and vice versa.
        const bool use_right = (side_ == FeistelSide::Right) != decrypt;
        if (use_right) {
            auto next = xor_bytes(left, function_->transform(right, key));
            left = std::move(right);
            right = std::move(next);
        } else {
            auto next = xor_bytes(right, function_->transform(left, key));
            right = std::move(left);
            left = std::move(next);
        }
    }
    if (!decrypt && final_swap_) left.swap(right);
    left.insert(left.end(), right.begin(), right.end());
    return left;
}
Bytes FeistelNetwork::encrypt_block(const Bytes& block) const { return process(block, false); }
Bytes FeistelNetwork::decrypt_block(const Bytes& block) const { return process(block, true); }
}
