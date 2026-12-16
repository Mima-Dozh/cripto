#include "crypto/context.hpp"
#include <algorithm>
#include <array>
#include <fstream>
#include <functional>
#include <limits>
#include <stdexcept>
#include <thread>

namespace crypto {
namespace {
void check_padding(std::size_t block, PaddingMode mode) {
    if (!block || block > 255) throw std::invalid_argument("Padding block size must be 1..255");
    switch (mode) {
        case PaddingMode::Zeros: case PaddingMode::ANSI_X923:
        case PaddingMode::PKCS7: case PaddingMode::ISO10126: return;
    }
    throw std::invalid_argument("Invalid padding mode");
}
std::size_t padded_size(std::size_t size, std::size_t block, PaddingMode mode) {
    auto extra = block - size % block;
    if (mode == PaddingMode::Zeros && extra == block) extra = 0;
    if (size > std::numeric_limits<std::size_t>::max() - extra)
        throw std::length_error("Padded size overflow");
    return size + extra;
}
void parallel_for(std::size_t count, std::size_t workers,
                  const std::function<void(std::size_t)>& action) {
    // Avoid starting a thread for every block or for a tiny input.
    workers = std::min(workers, std::max<std::size_t>(1, count / 64));
    if (workers == 1) {
        for (std::size_t i = 0; i < count; ++i) action(i);
        return;
    }
    std::vector<std::future<void>> tasks;
    for (std::size_t worker = 0; worker < workers; ++worker) {
        const auto first = count * worker / workers;
        const auto last = count * (worker + 1) / workers;
        tasks.push_back(std::async(std::launch::async, [&, first, last] {
            for (auto i = first; i < last; ++i) action(i);
        }));
    }
    for (auto& task : tasks) task.get();
}
Bytes block_at(const Bytes& data, std::size_t index, std::size_t block) {
    const auto start = data.begin() + static_cast<std::ptrdiff_t>(index * block);
    return Bytes(start, start + static_cast<std::ptrdiff_t>(block));
}
void put_block(Bytes& output, std::size_t index, const Bytes& block) {
    std::copy(block.begin(), block.end(), output.begin() + static_cast<std::ptrdiff_t>(index * block.size()));
}
// Big-endian arithmetic modulo 2^(8 * block size), including 128-bit DEAL counters.
void add_mod(Bytes& value, const Bytes& increment) {
    unsigned carry = 0;
    for (std::size_t i = value.size(); i-- > 0;) {
        carry += static_cast<unsigned>(value[i]) + increment[i];
        value[i] = static_cast<Byte>(carry);
        carry >>= 8;
    }
}
Bytes counter_at(Bytes initial, Bytes step, std::size_t index) {
    while (index) {
        if (index & 1) add_mod(initial, step);
        index >>= 1;
        if (index) add_mod(step, step);
    }
    return initial;
}

// One object per operation. State persists across file chunks, never across messages.
class ModeProcessor {
public:
    ModeProcessor(const ISymmetricCipher& cipher, CipherMode mode, bool decrypt,
                  Bytes iv, Bytes delta, std::size_t workers)
        : cipher_(cipher), mode_(mode), decrypt_(decrypt), initial_(iv), feedback_(std::move(iv)),
          delta_(std::move(delta)), workers_(workers) {}
    Bytes process(const Bytes& input) {
        const auto block = cipher_.block_size();
        if (input.size() % block) throw std::invalid_argument("Input is not block aligned");
        const auto count = input.size() / block;
        Bytes output(input.size());
        if (!count) return output;
        if (count > std::numeric_limits<std::size_t>::max() - index_)
            throw std::length_error("Block counter overflow");
        if (mode_ == CipherMode::ECB || mode_ == CipherMode::CTR || mode_ == CipherMode::RandomDelta ||
            (decrypt_ && (mode_ == CipherMode::CBC || mode_ == CipherMode::CFB || mode_ == CipherMode::PCBC))) {
            parallel_for(count, workers_, [&](std::size_t i) {
                const auto current = block_at(input, i, block);
                Bytes result;
                switch (mode_) {
                    case CipherMode::ECB:
                        result = decrypt_ ? cipher_.decrypt_block(current) : cipher_.encrypt_block(current);
                        break;
                    case CipherMode::CTR: {
                        Bytes one(block, 0); one.back() = 1;
                        const auto keystream = cipher_.encrypt_block(counter_at(initial_, one, index_ + i));
                        result = decrypt_ ? xor_bytes(current, keystream)
                                          : xor_bytes(current, keystream);
                        break;
                    }
                    case CipherMode::RandomDelta: {
                        const auto mask = counter_at(initial_, delta_, index_ + i);
                        result = decrypt_ ? xor_bytes(cipher_.decrypt_block(current), mask)
                                          : cipher_.encrypt_block(xor_bytes(current, mask));
                        break;
                    }
                    case CipherMode::CBC:
                        result = xor_bytes(cipher_.decrypt_block(current), i ? block_at(input, i - 1, block) : feedback_);
                        break;
                    case CipherMode::CFB: {
                        const auto keystream = cipher_.encrypt_block(
                            i ? block_at(input, i - 1, block) : feedback_);
                        auto decrypted_block = xor_bytes(current, keystream);
                        result = std::move(decrypted_block);
                        break;
                    }
                    case CipherMode::PCBC:
                        result = cipher_.decrypt_block(current); // Followed by a cheap XOR prefix pass.
                        break;
                    default: throw std::logic_error("Unexpected parallel mode");
                }
                put_block(output, i, result);
            });
            if (mode_ == CipherMode::PCBC) {
                for (std::size_t i = 0; i < count; ++i) {
                    auto plain = xor_bytes(block_at(output, i, block), feedback_);
                    feedback_ = xor_bytes(plain, block_at(input, i, block));
                    put_block(output, i, plain);
                }
            } else if (mode_ == CipherMode::CBC || mode_ == CipherMode::CFB) {
                feedback_ = block_at(input, count - 1, block);
            }
        } else {
            for (std::size_t i = 0; i < count; ++i) {
                const auto current = block_at(input, i, block);
                Bytes result;
                switch (mode_) {
                    case CipherMode::CBC:
                        result = cipher_.encrypt_block(xor_bytes(current, feedback_));
                        feedback_ = result;
                        break;
                    case CipherMode::PCBC:
                        result = cipher_.encrypt_block(xor_bytes(current, feedback_));
                        feedback_ = xor_bytes(current, result);
                        break;
                    case CipherMode::CFB: {
                        const auto keystream = cipher_.encrypt_block(feedback_);
                        result = xor_bytes(current, keystream);
                        feedback_ = result;
                        break;
                    }
                    case CipherMode::OFB:
                        feedback_ = cipher_.encrypt_block(feedback_);
                        result = xor_bytes(current, feedback_);
                        break;
                    default: throw std::logic_error("Unexpected sequential mode");
                }
                put_block(output, i, result);
            }
        }
        index_ += count;
        return output;
    }
private:
    const ISymmetricCipher& cipher_;
    CipherMode mode_;
    bool decrypt_;
    Bytes initial_, feedback_, delta_;
    std::size_t workers_, index_ = 0;
};
constexpr std::array<char, 8> MAGIC = {'C','L','A','B','1','\r','\n','\0'};
void write_bytes(std::ofstream& out, const Bytes& bytes) {
    if (!bytes.empty()) out.write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
    if (!out) throw std::runtime_error("Cannot write output file");
}
Bytes read_bytes(std::ifstream& in, std::size_t size) {
    Bytes result(size);
    if (size) in.read(reinterpret_cast<char*>(result.data()), static_cast<std::streamsize>(size));
    if (!in) throw std::runtime_error("Cannot read input file (possibly truncated)");
    return result;
}
}

Bytes add_padding(const Bytes& input, std::size_t block, PaddingMode mode) {
    check_padding(block, mode);
    const auto size = padded_size(input.size(), block, mode);
    const auto amount = size - input.size();
    Bytes output = input;
    if (!amount) return output;
    if (mode == PaddingMode::ISO10126) {
        auto noise = random_bytes(amount - 1);
        output.insert(output.end(), noise.begin(), noise.end());
        output.push_back(static_cast<Byte>(amount));
    } else {
        output.resize(size, mode == PaddingMode::PKCS7 ? static_cast<Byte>(amount) : 0);
        if (mode == PaddingMode::ANSI_X923) output.back() = static_cast<Byte>(amount);
    }
    return output;
}
Bytes remove_padding(const Bytes& input, std::size_t block, PaddingMode mode,
                     std::optional<std::size_t> original_size) {
    check_padding(block, mode);
    if (input.size() % block) throw std::invalid_argument("Padded data is not block aligned");
    std::size_t size;
    if (mode == PaddingMode::Zeros) {
        if (!original_size) throw std::invalid_argument("Zeros padding requires original size");
        size = *original_size;
        if (size > input.size() || padded_size(size, block, mode) != input.size())
            throw std::invalid_argument("Invalid original size for Zeros padding");
        if (!std::all_of(input.begin() + static_cast<std::ptrdiff_t>(size), input.end(), [](Byte b) { return b == 0; }))
            throw std::invalid_argument("Invalid zero padding");
    } else {
        if (input.empty()) throw std::invalid_argument("Missing padding block");
        const auto amount = input.back();
        if (!amount || amount > block || amount > input.size()) throw std::invalid_argument("Invalid padding length");
        size = input.size() - amount;
        for (std::size_t i = size; i + 1 < input.size(); ++i) {
            if (mode == PaddingMode::PKCS7 && input[i] != amount) throw std::invalid_argument("Invalid PKCS7 padding");
            if (mode == PaddingMode::ANSI_X923 && input[i] != 0) throw std::invalid_argument("Invalid ANSI X.923 padding");
        }
        if (original_size && *original_size != size) throw std::invalid_argument("Original size mismatch");
    }
    return Bytes(input.begin(), input.begin() + static_cast<std::ptrdiff_t>(size));
}

CipherContext::CipherContext(std::unique_ptr<ISymmetricCipher> cipher, const Bytes& key,
                             CipherMode mode, PaddingMode padding,
                             std::vector<ModeArgument> arguments)
    : mode_(mode), padding_(padding),
      workers_(std::max(1U, std::thread::hardware_concurrency())) {
    if (!cipher) throw std::invalid_argument("Missing cipher");
    const auto block = cipher->block_size();
    check_padding(block, padding);
    switch (mode) {
        case CipherMode::ECB: case CipherMode::CBC: case CipherMode::PCBC: case CipherMode::CFB:
        case CipherMode::OFB: case CipherMode::CTR: case CipherMode::RandomDelta: break;
        default: throw std::invalid_argument("Invalid cipher mode");
    }
    if (mode != CipherMode::ECB) {
        if (block > INITIALIZATION_VECTOR.size())
            throw std::invalid_argument("Block size exceeds the fixed IV size");
        iv_.assign(INITIALIZATION_VECTOR.begin(), INITIALIZATION_VECTOR.begin() + block);
    }
    bool have_workers = false, have_delta = false;
    for (const auto& argument : arguments) {
        if (const auto* value = std::get_if<WorkerCount>(&argument)) {
            if (have_workers || !value->value || value->value > 256)
                throw std::invalid_argument("Worker count must be specified once, in range 1..256");
            workers_ = value->value; have_workers = true;
        } else {
            if (have_delta || mode != CipherMode::RandomDelta) throw std::invalid_argument("Delta is only valid once for RandomDelta");
            delta_ = std::get<Delta>(argument).value; have_delta = true;
        }
    }
    workers_ = std::min<std::size_t>(workers_, 256);
    if (mode == CipherMode::RandomDelta) {
        if (!have_delta) { delta_ = random_bytes(block); delta_.back() |= 1; }
        if (delta_.size() != block || !(delta_.back() & 1))
            throw std::invalid_argument("RandomDelta requires a block-sized odd delta");
    }
    cipher->set_key(key);
    cipher_ = std::move(cipher);
}
Bytes CipherContext::process_memory(const Bytes& input, bool decrypt,
                                    std::optional<std::size_t> size) const {
    ModeProcessor processor(*cipher_, mode_, decrypt, iv_, delta_, workers_);
    if (decrypt) return remove_padding(processor.process(input), cipher_->block_size(), padding_, size);
    return processor.process(add_padding(input, cipher_->block_size(), padding_));
}
std::future<Bytes> CipherContext::encrypt(Bytes input) const {
    return std::async(std::launch::async, [self = *this, input = std::move(input)] {
        return self.process_memory(input, false, std::nullopt);
    });
}
std::future<Bytes> CipherContext::decrypt(Bytes input, std::optional<std::size_t> size) const {
    return std::async(std::launch::async, [self = *this, input = std::move(input), size] {
        return self.process_memory(input, true, size);
    });
}
std::future<void> CipherContext::encrypt(Bytes input, Bytes& output) const {
    return std::async(std::launch::async, [self = *this, input = std::move(input), &output] {
        output = self.process_memory(input, false, std::nullopt);
    });
}
std::future<void> CipherContext::decrypt(Bytes input, Bytes& output, std::optional<std::size_t> size) const {
    return std::async(std::launch::async, [self = *this, input = std::move(input), &output, size] {
        output = self.process_memory(input, true, size);
    });
}
std::future<void> CipherContext::encrypt(const std::filesystem::path& input, const std::filesystem::path& output) const {
    return std::async(std::launch::async, [self = *this, input, output] { self.process_file(input, output, false); });
}
std::future<void> CipherContext::decrypt(const std::filesystem::path& input, const std::filesystem::path& output) const {
    return std::async(std::launch::async, [self = *this, input, output] { self.process_file(input, output, true); });
}
void CipherContext::process_file(const std::filesystem::path& input_path,
                                 const std::filesystem::path& output_path, bool decrypt) const {
    namespace fs = std::filesystem;
    if (fs::exists(output_path)) throw std::invalid_argument("Output file already exists: " + output_path.string());
    std::ifstream input(input_path, std::ios::binary | std::ios::ate);
    if (!input) throw std::runtime_error("Cannot open input file: " + input_path.string());
    const auto end = input.tellg();
    if (end < 0 || static_cast<std::uintmax_t>(end) > std::numeric_limits<std::size_t>::max())
        throw std::length_error("Unsupported file size");
    const auto file_size = static_cast<std::size_t>(end);
    input.seekg(0);
    const auto block = cipher_->block_size();
    auto original_size = file_size;
    auto payload_size = file_size;
    if (decrypt) {
        const auto header = read_bytes(input, 16);
        if (!std::equal(MAGIC.begin(), MAGIC.end(), header.begin())) throw std::invalid_argument("Invalid lab1 file header");
        std::uint64_t size = 0;
        for (std::size_t i = 8; i < 16; ++i) size = (size << 8) | header[i];
        if (size > std::numeric_limits<std::size_t>::max()) throw std::length_error("Original size overflow");
        original_size = static_cast<std::size_t>(size);
        payload_size = file_size - 16;
        if (padded_size(original_size, block, padding_) != payload_size)
            throw std::invalid_argument("File length does not match header and padding");
    }
    auto temporary = output_path;
    temporary += ".tmp-" + to_hex(random_bytes(12));
    try {
        std::ofstream output(temporary, std::ios::binary | std::ios::trunc);
        if (!output) throw std::runtime_error("Cannot create output file: " + temporary.string());
        if (!decrypt) {
            Bytes header(MAGIC.begin(), MAGIC.end());
            for (unsigned i = 0; i < 8; ++i)
                header.push_back(static_cast<Byte>(static_cast<std::uint64_t>(original_size) >> (56 - 8 * i)));
            write_bytes(output, header);
        }
        ModeProcessor processor(*cipher_, mode_, decrypt, iv_, delta_, workers_);
        const std::size_t chunk = (64 * 1024 / block) * block;
        std::size_t remaining = payload_size, written = 0;
        // Keep the last chunk for padding validation/removal.
        while (remaining > chunk) {
            auto result = processor.process(read_bytes(input, chunk));
            write_bytes(output, result);
            written += result.size(); remaining -= chunk;
        }
        auto tail = read_bytes(input, remaining);
        if (decrypt) {
            if (written > original_size) throw std::invalid_argument("Invalid original length");
            tail = remove_padding(processor.process(tail), block, padding_, original_size - written);
        } else {
            tail = processor.process(add_padding(tail, block, padding_));
        }
        write_bytes(output, tail);
        if (input.peek() != std::char_traits<char>::eof()) throw std::runtime_error("Input file changed while reading");
        output.close();
        if (!output) throw std::runtime_error("Cannot finish output file");
        if (fs::exists(output_path)) throw std::runtime_error("Output file appeared during operation");
        fs::rename(temporary, output_path);
    } catch (...) {
        std::error_code ignored;
        fs::remove(temporary, ignored);
        throw;
    }
}
}
