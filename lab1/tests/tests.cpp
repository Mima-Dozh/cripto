#include "crypto/context.hpp"
#include "crypto/deal.hpp"
#include <algorithm>
#include <array>
#include <fstream>
#include <functional>
#include <iostream>
#include <iterator>
#include <numeric>
#include <random>
#include <stdexcept>

using namespace crypto;
namespace fs = std::filesystem;
namespace {
void require(bool condition, const std::string& message) {
    if (!condition) throw std::runtime_error(message);
}
template<class F> void rejects(F action, const std::string& message) {
    try { action(); } catch (const std::exception&) { return; }
    throw std::runtime_error("Expected rejection: " + message);
}
Bytes sequence(std::size_t size) {
    std::mt19937 random(2526);
    Bytes result(size);
    for (auto& b : result) b = static_cast<Byte>(random() & 255);
    if (size) result.back() = 0;
    return result;
}
std::unique_ptr<ISymmetricCipher> cipher_for(std::size_t key_size) {
    if (key_size == 8) return std::make_unique<DES>();
    return std::make_unique<DEAL>();
}
CipherContext context_for(std::size_t key_size, CipherMode mode, PaddingMode padding, std::size_t workers = 4) {
    const auto block = key_size == 8 ? 8U : 16U;
    std::vector<ModeArgument> options{WorkerCount{workers}};
    if (mode == CipherMode::RandomDelta) { Bytes d(block, 0x71); options.push_back(Delta{d}); }
    return CipherContext(cipher_for(key_size), sequence(key_size), mode, padding, options);
}
void permutation_tests() {
    const auto value = from_hex("8123");
    require(permute_bits(value, {1,8,9,16}) == from_hex("D0"), "MSB one-based permutation");
    require(permute_bits(value, {0,7,8,15}, BitOrder::MostSignificantFirst, 0) == from_hex("D0"), "MSB zero-based");
    require(permute_bits(value, {1,8,9,16}, BitOrder::LeastSignificantFirst) == from_hex("B0"), "LSB one-based");
    require(permute_bits(value, {0,7,8,15}, BitOrder::LeastSignificantFirst, 0) == from_hex("B0"), "LSB zero-based");
    require(permute_bits({0x80}, {1,1,1,1,1,1,1,1,1}) == from_hex("FF80"), "P expansion and trailing bits");
    require(permute_bits({}, {}).empty(), "Empty permutation");
    std::vector<std::size_t> identity(16); std::iota(identity.begin(), identity.end(), 1);
    require(permute_bits(value, identity) == value, "Identity permutation");
    rejects([&] { permute_bits(value, {0}); }, "origin");
    rejects([&] { permute_bits(value, {17}); }, "range");
    rejects([&] { permute_bits(value, {}, BitOrder::MostSignificantFirst, 2); }, "bit origin");
}
void des_tests() {
    const std::array<std::array<const char*, 3>, 3> vectors = {{
        {{"133457799BBCDFF1", "0123456789ABCDEF", "85E813540F0AB405"}},
        {{"0000000000000000", "0000000000000000", "8CA64DE9C1B123A7"}},
        {{"FFFFFFFFFFFFFFFF", "FFFFFFFFFFFFFFFF", "7359B2163E4EDC58"}}
    }};
    for (const auto& v : vectors) {
        DES des(from_hex(v[0]));
        require(des.encrypt_block(from_hex(v[1])) == from_hex(v[2]), "DES known-answer encryption");
        require(des.decrypt_block(from_hex(v[2])) == from_hex(v[1]), "DES known-answer decryption");
    }
    const auto keys = DesKeyExpansion{}.expand(from_hex("133457799BBCDFF1"));
    require(keys.size() == 16 && keys.front() == from_hex("1B02EFFC7072") && keys.back() == from_hex("CB3D8B0E17F5"), "DES schedule");
    require(DesRoundFunction{}.transform(from_hex("F0AAF0AA"), keys.front()) == from_hex("234AA9BB"), "DES first F");
    DES unkeyed;
    rejects([&] { unkeyed.encrypt_block(Bytes(8)); }, "unset key");
    rejects([&] { unkeyed.set_key(Bytes(7)); }, "DES key length");
    DES des(from_hex("133457799BBCDFF1"));
    rejects([&] { des.encrypt_block(Bytes(9)); }, "DES block length");
    auto parity = from_hex("133457799BBCDFF1"); for (auto& b : parity) b ^= 1;
    require(DES(parity).encrypt_block(Bytes(8)) == des.encrypt_block(Bytes(8)), "DES parity ignored");
}
void deal_tests() {
    // Independent alternating-half description, with an explicitly unrolled schedule.
    DES fixed(from_hex("0123456789ABCDEF"));
    const auto k0 = from_hex("0011223344556677"), k1 = from_hex("8899AABBCCDDEEFF");
    const auto r0 = fixed.encrypt_block(k0);
    const auto r1 = fixed.encrypt_block(xor_bytes(k1, r0));
    const auto r2 = fixed.encrypt_block(xor_bytes(xor_bytes(k0, r1), from_hex("8000000000000000")));
    const auto r3 = fixed.encrypt_block(xor_bytes(xor_bytes(k1, r2), from_hex("4000000000000000")));
    const auto r4 = fixed.encrypt_block(xor_bytes(xor_bytes(k0, r3), from_hex("2000000000000000")));
    const auto r5 = fixed.encrypt_block(xor_bytes(xor_bytes(k1, r4), from_hex("1000000000000000")));
    const RoundKeys expected{r0,r1,r2,r3,r4,r5};
    auto key = k0; key.insert(key.end(), k1.begin(), k1.end());
    require(DealKeyExpansion{}.expand(key) == expected, "DEAL-128 schedule constants");
    for (const auto size : {16U,24U,32U}) {
        auto master = sequence(size);
        auto keys = DealKeyExpansion{}.expand(master);
        require(keys.size() == (size == 32 ? 8U : 6U), "DEAL round count");
        DEAL deal(master);
        for (std::size_t sample = 0; sample < 12; ++sample) {
            auto plain = sequence(16); plain[sample] = static_cast<Byte>(sample * 19);
            Bytes left(plain.begin(), plain.begin() + 8), right(plain.begin() + 8, plain.end());
            for (std::size_t i = 0; i < keys.size(); i += 2) {
                right = xor_bytes(right, DES(keys[i]).encrypt_block(left));
                left = xor_bytes(left, DES(keys[i + 1]).encrypt_block(right));
            }
            left.insert(left.end(), right.begin(), right.end());
            require(deal.encrypt_block(plain) == left, "DEAL alternating-half oracle");
            require(deal.decrypt_block(left) == plain, "DEAL inverse");
        }
    }
    rejects([] { DEAL invalid(Bytes(8)); }, "DEAL key size");
    require(DesRoundAdapter{}.transform(k0, k1) == DES(k1).encrypt_block(k0), "DES adapter");
}
void padding_tests() {
    const Bytes data{0x11, 0, 0};
    require(add_padding(data, 8, PaddingMode::Zeros) == from_hex("1100000000000000"), "Zeros bytes");
    require(add_padding(data, 8, PaddingMode::ANSI_X923) == from_hex("1100000000000005"), "X923 bytes");
    require(add_padding(data, 8, PaddingMode::PKCS7) == from_hex("1100000505050505"), "PKCS7 bytes");
    for (unsigned p = 0; p < 4; ++p) for (std::size_t size = 0; size < 33; ++size) {
        auto plain = sequence(size);
        auto padded = add_padding(plain, 8, static_cast<PaddingMode>(p));
        require(remove_padding(padded, 8, static_cast<PaddingMode>(p), size) == plain, "Padding round-trip");
    }
    rejects([] { remove_padding(Bytes(8), 8, PaddingMode::Zeros); }, "ambiguous zeros");
    rejects([] { remove_padding(from_hex("1100000000000105"), 8, PaddingMode::ANSI_X923); }, "bad X923");
    rejects([] { remove_padding(from_hex("1100000505050405"), 8, PaddingMode::PKCS7); }, "bad PKCS7");
    rejects([] { remove_padding(Bytes(8), 8, PaddingMode::ISO10126); }, "zero pad length");
    rejects([] { remove_padding(Bytes(8, 9), 8, PaddingMode::ISO10126); }, "oversized pad length");
    rejects([] { remove_padding(Bytes(7), 8, PaddingMode::PKCS7); }, "unaligned data");
    rejects([] { remove_padding(Bytes(8), 8, PaddingMode::Zeros, 9); }, "bad original size");
}
// Cheap invertible cipher exercises mode equations and chunk boundaries independently of DES.
class ToyCipher final : public ISymmetricCipher {
public:
    void set_key(const Bytes& key) override { require(key.size() == 8, "toy key"); key_ = key; }
    Bytes encrypt_block(const Bytes& input) const override {
        auto value = xor_bytes(input, key_); std::rotate(value.begin(), value.begin() + 1, value.end()); return value;
    }
    Bytes decrypt_block(const Bytes& input) const override {
        auto value = input; std::rotate(value.begin(), value.end() - 1, value.end()); return xor_bytes(value, key_);
    }
    std::size_t block_size() const noexcept override { return 8; }
private: Bytes key_;
};
CipherContext toy_context(CipherMode mode, PaddingMode padding, std::size_t workers = 4) {
    std::vector<ModeArgument> options{WorkerCount{workers}};
    if (mode == CipherMode::RandomDelta) options.push_back(Delta{from_hex("0000000000000003")});
    return CipherContext(std::make_unique<ToyCipher>(), sequence(8), mode, padding, options);
}
Bytes mode_oracle(const Bytes& input, CipherMode mode) {
    ToyCipher cipher; cipher.set_key(sequence(8));
    Bytes result, state = from_hex("0001020304050607");
    std::uint64_t counter = UINT64_C(0x0001020304050607);
    for (std::size_t pos = 0; pos < input.size(); pos += 8) {
        Bytes block(input.begin() + static_cast<std::ptrdiff_t>(pos), input.begin() + static_cast<std::ptrdiff_t>(pos + 8));
        Bytes encrypted;
        if (mode == CipherMode::ECB) encrypted = cipher.encrypt_block(block);
        if (mode == CipherMode::CBC || mode == CipherMode::PCBC) {
            encrypted = cipher.encrypt_block(xor_bytes(block, state));
            state = mode == CipherMode::CBC ? encrypted : xor_bytes(block, encrypted);
        }
        if (mode == CipherMode::CFB) { encrypted = xor_bytes(block, cipher.encrypt_block(state)); state = encrypted; }
        if (mode == CipherMode::OFB) { state = cipher.encrypt_block(state); encrypted = xor_bytes(block, state); }
        if (mode == CipherMode::CTR || mode == CipherMode::RandomDelta) {
            Bytes mask(8);
            for (unsigned i = 0; i < 8; ++i) mask[7 - i] = static_cast<Byte>(counter >> (i * 8));
            encrypted = mode == CipherMode::CTR ? xor_bytes(block, cipher.encrypt_block(mask)) : cipher.encrypt_block(xor_bytes(block, mask));
            counter += mode == CipherMode::CTR ? 1 : 3;
        }
        result.insert(result.end(), encrypted.begin(), encrypted.end());
    }
    return result;
}
void mode_tests() {
    // FIPS PUB 81, tables C1 and D3 (full-block CFB).
    const auto nist_plain = from_hex("4E6F77206973207468652074696D6520666F7220616C6C20");
    for (const auto& vector : std::array<std::pair<CipherMode, const char*>, 2>{{
            {CipherMode::CBC, "E5C7CDDE872BF27C43E934008C389C0F683788499A7C05F6"},
            {CipherMode::CFB, "F3096249C7F46E51A69E839B1A92F78403467133898EA622"}}}) {
        CipherContext context(std::make_unique<DES>(), from_hex("0123456789ABCDEF"), vector.first,
                              PaddingMode::Zeros);
        // Adapt the first plaintext block to the fixed IV, retaining the published ciphertext.
        DES des(from_hex("0123456789ABCDEF"));
        const auto published_iv = from_hex("1234567890ABCDEF");
        const auto fixed_iv = from_hex("0001020304050607");
        const auto adjustment = vector.first == CipherMode::CBC
            ? xor_bytes(published_iv, fixed_iv)
            : xor_bytes(des.encrypt_block(published_iv), des.encrypt_block(fixed_iv));
        auto adapted_plain = nist_plain;
        for (std::size_t i = 0; i < adjustment.size(); ++i) adapted_plain[i] ^= adjustment[i];
        require(context.encrypt(adapted_plain).get() == from_hex(vector.second), "FIPS 81 mode encryption");
        require(context.decrypt(from_hex(vector.second), adapted_plain.size()).get() == adapted_plain, "FIPS 81 mode decryption");
    }
    for (unsigned m = 0; m < 7; ++m) {
        const auto mode = static_cast<CipherMode>(m);
        auto plain = sequence(8192);
        const auto expected = mode_oracle(plain, mode);
        auto context = toy_context(mode, PaddingMode::Zeros);
        require(context.encrypt(plain).get() == expected, "Mode oracle " + std::to_string(m));
        require(context.decrypt(expected, plain.size()).get() == plain, "Mode inverse");
        require(toy_context(mode, PaddingMode::Zeros, 1).encrypt(plain).get() == expected, "Parallel == sequential");
    }
    for (const auto key_size : {8U,16U,24U,32U}) for (unsigned m = 0; m < 7; ++m) for (unsigned p = 0; p < 4; ++p) {
        auto context = context_for(key_size, static_cast<CipherMode>(m), static_cast<PaddingMode>(p));
        for (const auto size : {0U,1U,7U,8U,9U,15U,16U,17U,31U,32U,33U}) {
            const auto plain = sequence(size);
            const auto encrypted = context.encrypt(plain).get();
            require(context.decrypt(encrypted, plain.size()).get() == plain, "Cipher/mode/padding round-trip");
        }
    }
    // Fixed 128-bit IV and counter increment for DEAL.
    const auto iv = from_hex("000102030405060708090A0B0C0D0E0F");
    const auto next = from_hex("000102030405060708090A0B0C0D0E10");
    const auto key = sequence(16); DEAL deal(key);
    CipherContext ctr(std::make_unique<DEAL>(), key, CipherMode::CTR, PaddingMode::Zeros);
    auto expected = deal.encrypt_block(iv); auto second = deal.encrypt_block(next);
    expected.insert(expected.end(), second.begin(), second.end());
    require(ctr.encrypt(Bytes(32)).get() == expected, "128-bit fixed CTR IV");
    // Delta makes the low 64 bits overflow on the second block.
    CipherContext rd(std::make_unique<DEAL>(), key, CipherMode::RandomDelta, PaddingMode::Zeros,
                     {Delta{from_hex("0000000000000000F7F6F5F4F3F2F1F1")}});
    expected = deal.encrypt_block(iv);
    second = deal.encrypt_block(from_hex("00010203040506080000000000000000"));
    expected.insert(expected.end(), second.begin(), second.end());
    require(rd.encrypt(Bytes(32)).get() == expected, "128-bit RandomDelta carry");
}
void async_and_error_tests() {
    auto context = context_for(8, CipherMode::CBC, PaddingMode::PKCS7);
    Bytes output;
    context.encrypt(sequence(13), output).get();
    context.decrypt(output, output).get();
    require(output == sequence(13), "Reference overload and in-place usage");
    auto a = context.encrypt(sequence(1025)); auto b = context.encrypt(sequence(2049));
    require(context.decrypt(a.get()).get() == sequence(1025), "Concurrent first message");
    require(context.decrypt(b.get()).get() == sequence(2049), "Concurrent second message");
    auto detached = context_for(16, CipherMode::CTR, PaddingMode::PKCS7).encrypt(sequence(100));
    require(context_for(16, CipherMode::CTR, PaddingMode::PKCS7).decrypt(detached.get()).get() == sequence(100), "Context lifetime");
    rejects([&] { context.decrypt(Bytes(7)).get(); }, "async malformed block");
    require(context.iv() == from_hex("0001020304050607"), "DES uses fixed IV");
    require(context_for(16, CipherMode::CBC, PaddingMode::PKCS7).iv()
            == from_hex("000102030405060708090A0B0C0D0E0F"), "DEAL uses fixed IV");
    require(context_for(8, CipherMode::ECB, PaddingMode::PKCS7).iv().empty(), "ECB has no IV");
    rejects([] { CipherContext c(std::make_unique<DES>(), Bytes(8), CipherMode::RandomDelta, PaddingMode::PKCS7, {Delta{Bytes(8)}}); }, "even delta");
    rejects([] { CipherContext c(std::make_unique<DES>(), Bytes(8), CipherMode::ECB, PaddingMode::PKCS7, {WorkerCount{0}}); }, "zero workers");
}
void write_file(const fs::path& path, const Bytes& bytes) {
    std::ofstream file(path, std::ios::binary);
    if (!bytes.empty()) file.write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
    require(static_cast<bool>(file), "Write test fixture");
}
Bytes read_file(const fs::path& path) {
    std::ifstream file(path, std::ios::binary);
    require(static_cast<bool>(file), "Read test fixture");
    return Bytes(std::istreambuf_iterator<char>(file), {});
}
void file_tests() {
    const auto directory = fs::temp_directory_path() / ("lab1-tests-" + to_hex(random_bytes(8)));
    fs::create_directories(directory);
    struct Cleanup { fs::path path; ~Cleanup() { std::error_code ec; fs::remove_all(path, ec); } } cleanup{directory};
    std::size_t number = 0;
    for (unsigned m = 0; m < 7; ++m) for (unsigned p = 0; p < 4; ++p)
        for (const auto size : {0U,7U,8U,65535U,65536U,65537U,131089U}) {
            const auto mode = static_cast<CipherMode>(m); const auto padding = static_cast<PaddingMode>(p);
            auto context = toy_context(mode, padding);
            const auto prefix = directory / std::to_string(number++);
            const fs::path source = prefix.string() + ".in", encrypted = prefix.string() + ".enc", restored = prefix.string() + ".out";
            const auto plain = sequence(size); write_file(source, plain);
            context.encrypt(source, encrypted).get(); context.decrypt(encrypted, restored).get();
            require(read_file(restored) == plain, "Streaming file round-trip");
            const auto container = read_file(encrypted);
            const Bytes payload(container.begin() + 16, container.end());
            if (padding != PaddingMode::ISO10126)
                require(payload == context.encrypt(plain).get(), "Streaming payload == memory ciphertext");
            rejects([&] { context.encrypt(source, restored).get(); }, "existing output");
        }
    auto context = toy_context(CipherMode::ECB, PaddingMode::PKCS7);
    rejects([&] { context.encrypt(directory / "missing", directory / "result").get(); }, "missing input");
    const auto bad = directory / "bad"; write_file(bad, Bytes(5));
    rejects([&] { context.decrypt(bad, directory / "result").get(); }, "truncated header");
    require(!fs::exists(directory / "result"), "Failed decrypt creates no result");
    const auto source = directory / "source"; write_file(source, sequence(9));
    const auto encoded = directory / "encoded"; context.encrypt(source, encoded).get();
    auto corrupted = read_file(encoded); corrupted[corrupted.size() - 2] ^= 0xFE; write_file(bad, corrupted);
    rejects([&] { context.decrypt(bad, directory / "result").get(); }, "corrupt padding");
    require(!fs::exists(directory / "result"), "No partial decrypted output");
    for (const auto& entry : fs::directory_iterator(directory))
        require(entry.path().string().find(".tmp-") == std::string::npos, "Temporary files cleaned");
}
}
int main() {
    const std::array<std::pair<const char*, std::function<void()>>, 7> tests = {{
        {"permutation", permutation_tests}, {"DES known answers", des_tests}, {"DEAL structure", deal_tests},
        {"padding", padding_tests}, {"modes and cipher combinations", mode_tests},
        {"async and validation", async_and_error_tests}, {"streaming files", file_tests}
    }};
    for (const auto& test : tests) {
        try { test.second(); std::cout << "[PASS] " << test.first << '\n'; }
        catch (const std::exception& error) { std::cerr << "[FAIL] " << test.first << ": " << error.what() << '\n'; return 1; }
    }
    std::cout << "All test groups passed.\n";
}
