#include "crypto2/rsa.hpp"
#include "crypto2/WienerAttack.hpp"
#include <algorithm>
#include <stdexcept>

RSA::KeyGenerator::KeyGenerator(Primality test, big_float probability, unsigned prime_bits)
    : probability_(probability), bits_(prime_bits) {
    PrimalityTest::validate_probability(probability);
    if (bits_ < 16 || bits_ > 4096) throw std::invalid_argument("prime size must lie in [16,4096] bits");
    switch (test) {
    case Primality::Fermat:
        test_ = std::make_unique<FermatTest>(random_);
        break;
    case Primality::SolovayStrassen:
        test_ = std::make_unique<SolovayStrassenTest>(random_);
        break;
    case Primality::MillerRabin:
        test_ = std::make_unique<MillerRabinTest>(random_);
        break;
    default:
        throw std::invalid_argument("unknown primality test");
    }
}
big_int RSA::KeyGenerator::prime() {
    for (;;) {
        big_int candidate = random_.odd_with_bits(bits_);
        if (test_->is_probable_prime(candidate, probability_)) return candidate;
    }
}
big_int RSA::KeyGenerator::fermat_steps(const big_int& p, const big_int& q) {
    if (p <= 2 || q <= 2 || (p & 1) == 0 || (q & 1) == 0)
        throw std::invalid_argument("Fermat step count requires positive odd factors");
    big_int n = p * q;
    big_int ceiling = arithmetic::sqrt_floor(n);
    if (ceiling * ceiling < n) ++ceiling;
    return (p + q) / 2 - ceiling;
}
KeyPair RSA::KeyGenerator::generate() {
    for (;;) {
        big_int p = prime();
        big_int q = prime();
        if (p == q || arithmetic::abs(p - q) < (big_int(1) << (bits_ - 3))) continue;
        if (fermat_steps(p, q) < (big_int(1) << (bits_ - 8))) continue;
        big_int n = p * q;
        big_int phi = (p - 1) * (q - 1);
        big_int e = 16777217;
        if (arithmetic::gcd::euclidean(e, phi) != 1) continue;
        big_int d = arithmetic::inverse(e, phi);
        if (d <= arithmetic::sqrt_floor(n)) continue;
        if (WienerAttack::recover({n, e}).d) continue;
        return {{n, e}, d, p, q, phi};
    }
}
KeyPair RSA::KeyGenerator::generate_vulnerable() {
    for (;;) {
        big_int p = prime();
        big_int q = prime();
        if (p == q) continue;
        big_int n = p * q;
        big_int phi = (p - 1) * (q - 1);
        big_int bound = arithmetic::sqrt_floor(arithmetic::sqrt_floor(n)) / 3;
        for (big_int d = 3; d < bound; d += 2) {
            if (arithmetic::gcd::euclidean(d, phi) != 1) continue;
            big_int e = arithmetic::inverse(d, phi);
            auto recovered = WienerAttack::recover({n, e});
            if (recovered.d && *recovered.d == d) return {{n, e}, d, p, q, phi};
        }
    }
}
RSA::RSA(Primality test, big_float probability, unsigned prime_bits)
    : generator_(test, probability, prime_bits), keys_(generator_.generate()) {
}
void RSA::regenerate() {
    keys_ = generator_.generate();
}
big_int RSA::encrypt_integer(const big_int& message) const {
    if (message < 0 || message >= keys_.public_key.n) throw std::invalid_argument("message outside [0,n)");
    return arithmetic::mod_pow(message, keys_.public_key.e, keys_.public_key.n);
}
big_int RSA::decrypt_integer(const big_int& ciphertext) const {
    if (ciphertext < 0 || ciphertext >= keys_.public_key.n) throw std::invalid_argument("ciphertext outside [0,n)");
    return arithmetic::mod_pow(ciphertext, keys_.d, keys_.public_key.n);
}
std::vector<big_int> RSA::encrypt(const std::vector<std::uint8_t>& bytes) const {
    std::vector<big_int> result;
    std::size_t offset = 0;
    while (offset < bytes.size()) {
        big_int block = 1; // sentinel preserves leading/trailing zero bytes and block lengths
        while (offset < bytes.size()) {
            big_int next_block = (block << 8) + bytes[offset];
            if (next_block >= keys_.public_key.n) break;
            block = next_block;
            ++offset;
        }
        if (block == 1) throw std::invalid_argument("RSA modulus too small to encode a byte");
        result.push_back(encrypt_integer(block));
    }
    return result;
}
std::vector<std::uint8_t> RSA::decrypt(const std::vector<big_int>& ciphertext) const {
    std::vector<std::uint8_t> result;
    for (const auto& value : ciphertext) {
        big_int block = decrypt_integer(value);
        std::vector<std::uint8_t> bytes;
        while (block > 1) {
            bytes.push_back((block & 255).convert_to<std::uint8_t>());
            block >>= 8;
        }
        if (block != 1 || bytes.empty())
            throw std::invalid_argument("invalid encoded RSA block");
        result.insert(result.end(), bytes.rbegin(), bytes.rend());
    }
    return result;
}
