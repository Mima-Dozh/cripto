#pragma once
#include "crypto/deal.hpp"
#include <array>
#include <memory>
#include <stdexcept>
#include <string>

namespace app {
inline constexpr std::array<const char*, 7> MODES = {"ECB", "CBC", "PCBC", "CFB", "OFB", "CTR", "RD"};
inline constexpr std::array<const char*, 4> PADDINGS = {"ZEROS", "X923", "PKCS7", "ISO10126"};
inline std::unique_ptr<crypto::ISymmetricCipher> make_cipher(const std::string& name) {
    if (name == "DES") return std::make_unique<crypto::DES>();
    if (name == "DEAL") return std::make_unique<crypto::DEAL>();
    throw std::invalid_argument("Algorithm: DES or DEAL");
}
}
