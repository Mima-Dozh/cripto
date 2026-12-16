#pragma once
#include "crypto/cipher.hpp"
#include <array>
#include <filesystem>
#include <future>
#include <optional>
#include <variant>

namespace crypto {
inline constexpr std::array<Byte, 32> INITIALIZATION_VECTOR = {
    0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07,
    0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F,
    0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17,
    0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F
};

enum class CipherMode { ECB, CBC, PCBC, CFB, OFB, CTR, RandomDelta };
enum class PaddingMode { Zeros, ANSI_X923, PKCS7, ISO10126 };
struct Delta { Bytes value; };
struct WorkerCount { std::size_t value; };
using ModeArgument = std::variant<Delta, WorkerCount>;

Bytes add_padding(const Bytes& input, std::size_t block_size, PaddingMode mode);
Bytes remove_padding(const Bytes& input, std::size_t block_size, PaddingMode mode,
                     std::optional<std::size_t> original_size = std::nullopt);

class CipherContext {
public:
    CipherContext(std::unique_ptr<ISymmetricCipher> cipher, const Bytes& key,
                  CipherMode mode, PaddingMode padding,
                  std::vector<ModeArgument> arguments = {});

    std::future<Bytes> encrypt(Bytes input) const;
    std::future<Bytes> decrypt(Bytes input,
                              std::optional<std::size_t> original_size = std::nullopt) const;
    // The output must remain alive and untouched until future.get() completes.
    std::future<void> encrypt(Bytes input, Bytes& output) const;
    std::future<void> decrypt(Bytes input, Bytes& output,
                             std::optional<std::size_t> original_size = std::nullopt) const;
    // Files use a small container with the original length, including for Zeros.
    std::future<void> encrypt(const std::filesystem::path& input,
                              const std::filesystem::path& output) const;
    std::future<void> decrypt(const std::filesystem::path& input,
                              const std::filesystem::path& output) const;
    const Bytes& iv() const noexcept { return iv_; }
    const Bytes& delta() const noexcept { return delta_; }
private:
    Bytes process_memory(const Bytes& input, bool decrypt,
                         std::optional<std::size_t> original_size) const;
    void process_file(const std::filesystem::path& input,
                      const std::filesystem::path& output, bool decrypt) const;
    std::shared_ptr<const ISymmetricCipher> cipher_;
    CipherMode mode_;
    PaddingMode padding_;
    Bytes iv_, delta_;
    std::size_t workers_;
};
}
