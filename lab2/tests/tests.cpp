#include "crypto2/rsa.hpp"
#include "crypto2/WienerAttack.hpp"
#include <iostream>
#include <limits>
#include <stdexcept>

namespace {
unsigned checks = 0;
void check(bool value, const char* description) {
    ++checks;
    if (!value) throw std::runtime_error(description);
}
template <class Function>
void invalid(Function fn) {
    bool thrown = false;
    try {
        fn();
    } catch (const std::invalid_argument&) {
        thrown = true;
    }
    check(thrown, "expected invalid_argument");
}
bool trial(unsigned n) {
    if (n < 2) return false;
    for (unsigned d = 2; d * d <= n; ++d)
        if (n % d == 0) return false;
    return true;
}
void test_big_float() {
    for (const big_int& n : std::vector<big_int>{1, 2, 8, 9, 12, 36, 100, 561}) {
        big_int exact = arithmetic::euler_phi::definition(n);
        big_float error = arithmetic::euler_phi::fourier_raw(n) - exact.convert_to<big_float>();
        check(boost::multiprecision::abs(error) < big_float("1e-80"), "high precision Fourier sum");
        check(arithmetic::euler_phi::fourier(n) == exact, "high precision Fourier rounding");
    }
    Random random(123);
    MillerRabinTest miller(random);
    SolovayStrassenTest solovay(random);
    big_float probability = 1 - big_float("1e-40");
    check(miller.rounds(probability) == 67, "high precision MR rounds");
    check(solovay.rounds(probability) == 133, "high precision SS rounds");
    check(miller.is_probable_prime(97, probability), "high precision prime confidence");
    invalid([&] { miller.rounds(std::numeric_limits<big_float>::quiet_NaN()); });
    invalid([&] { miller.rounds(std::numeric_limits<big_float>::infinity()); });
    invalid([] { arithmetic::euler_phi::fourier(-1); });
}
void test_arithmetic() {
    for (int a = -30; a <= 30; ++a)
        for (int b = -30; b <= 30; ++b) {
            auto result = arithmetic::gcd::extended(a, b);
            check(a * result.x + b * result.y == result.gcd, "Bezout identity");
            check(result.gcd == arithmetic::gcd::euclidean(a, b), "Euclidean gcd");
            check(result.gcd == arithmetic::gcd::binary(a, b), "binary gcd");
            int reference = 0;
            for (int d = 1; d <= 30; ++d)
                if (a % d == 0 && b % d == 0) reference = d;
            if (a == 0 && b == 0) reference = 0;
            check(result.gcd == reference, "independent gcd");
        }
    big_int large = (big_int(1) << 300) + 17;
    check(arithmetic::gcd::euclidean(large * 15, large * 21) == large * 3, "large gcd");
    check(arithmetic::gcd::binary(large * 15, large * 21) == large * 3, "large binary gcd");
    check(arithmetic::mod_pow(4, 13, 497) == 445, "modular exponent known vector");
    check(arithmetic::mod_pow(-2, 3, 5) == 2, "negative modular base");
    check(arithmetic::mod_pow(123, 0, 1) == 0, "zero exponent modulus 1");
    for (int a = -5; a <= 5; ++a)
        for (int exponent = 0; exponent < 12; ++exponent)
            for (int modulus = 1; modulus < 20; ++modulus) {
                big_int power = 1;
                for (int i = 0; i < exponent; ++i) power *= a;
                check(arithmetic::mod_pow(a, exponent, modulus) == arithmetic::mod(power, modulus), "mod_pow reference");
            }
    for (unsigned p : {3, 5, 7, 11, 13, 17, 19, 23, 29, 31})
        for (unsigned a = 0; a < p; ++a) {
            bool square = false;
            for (unsigned x = 1; x < p; ++x)
                if (x * x % p == a) square = true;
            int symbol = a == 0 ? 0 : square ? 1
                                             : -1;
            check(arithmetic::legendre(a, p) == symbol, "Legendre residues");
        }
    for (unsigned n = 1; n <= 199; n += 2)
        for (int a = -5; a < 20; ++a) {
            int reference = 1;
            for (const auto& pp : arithmetic::factor(n))
                for (unsigned i = 0; i < pp.exponent; ++i) reference *= arithmetic::legendre(a, pp.prime);
            check(arithmetic::jacobi(a, n) == reference, "Jacobi factorization reference");
        }
    for (unsigned n = 1; n <= 250; ++n) {
        auto exact = arithmetic::euler_phi::definition(n);
        check(exact == arithmetic::euler_phi::factorization(n), "phi factorization");
        check(exact == arithmetic::euler_phi::fourier(n), "phi Fourier");
        big_int lambda = arithmetic::carmichael(n);
        // Independent definition: least exponent that fixes all units.
        big_int reference = 1;
        for (;; ++reference) {
            bool works = true;
            for (unsigned a = 1; a < n; ++a)
                if (arithmetic::gcd::euclidean(a, n) == 1 && arithmetic::mod_pow(a, reference, n) != 1) {
                    works = false;
                    break;
                }
            if (works) break;
        }
        check(lambda == reference, "Carmichael exponent definition");
    }
    for (big_int n : std::vector<big_int>{0, 1, 2, 999, large * large - 1, large * large, large * large + 1}) {
        big_int root = arithmetic::sqrt_floor(n);
        check(root * root <= n && (root + 1) * (root + 1) > n, "integer square root");
    }
    invalid([] { arithmetic::mod_pow(2, -1, 5); });
    invalid([] { arithmetic::mod_pow(2, 1, 0); });
    invalid([] { arithmetic::jacobi(1, 2); });
    invalid([] { arithmetic::legendre(2, 9); });
    invalid([] { arithmetic::euler_phi::definition(0); });
    invalid([] { arithmetic::euler_phi::factorization(-1); });
    invalid([] { arithmetic::carmichael(0); });
    invalid([] { arithmetic::euler_phi::fourier(0); });
    invalid([] { arithmetic::inverse(2, 4); });
    invalid([] { arithmetic::sqrt_floor(-1); });
}
void primality() {
    Random random(202627);
    FermatTest fermat(random);
    SolovayStrassenTest solovay(random);
    MillerRabinTest miller(random);
    check(miller.rounds(big_float(".5")) == 1 && miller.rounds(big_float(".99")) == 4, "MR round bound");
    check(solovay.rounds(big_float(".99")) == 7, "SS round bound");
    for (PrimalityTest* tester : std::vector<PrimalityTest*>{&fermat, &solovay, &miller}) {
        for (unsigned n = 0; n <= 2000; ++n)
            check(tester->is_probable_prime(n, big_float(".999999999")) == trial(n), "primality trial reference");
        for (big_float invalid_p : {big_float(".49"), big_float("1."), std::numeric_limits<big_float>::quiet_NaN(), std::numeric_limits<big_float>::infinity()})
            invalid([&] { tester->is_probable_prime(2, invalid_p); });
        check(!tester->is_probable_prime(-7, big_float(".9")), "negative composite");
    }
    check(fermat.iteration(561, 2), "Fermat Carmichael counterexample");
    check(!miller.iteration(561, 2), "MR detects Carmichael");
    check(miller.iteration(2047, 2), "MR strong pseudoprime at base 2");
    check(!miller.iteration(2047, 3), "MR detects pseudoprime at base 3");
    for (unsigned bits : {2, 16, 64, 129, 256})
        for (unsigned i = 0; i < 30; ++i) {
            big_int n = random.odd_with_bits(bits);
            check(arithmetic::bit_length(n) == bits && (n & 1) == 1, "candidate bit length and parity");
            big_int value = random.below(n);
            check(value >= 0 && value < n, "random range");
        }
}
void rsa_and_attack() {
    auto known = WienerAttack::recover({90581, 17993});
    check(known.d && *known.d == 5 && *known.phi == 89964, "known Wiener key");
    check(known.convergents.size() == 2, "known continued fraction length");
    check(known.convergents[0].numerator == 0 && known.convergents[0].denominator == 1, "zero convergent");
    check(known.convergents.back().numerator == 1 && known.convergents.back().denominator == 5, "successful convergent");
    check(!WienerAttack::recover({3233, 17}).d, "nonvulnerable known RSA key");
    check(arithmetic::mod_pow(65, 17, 3233) == 2790, "known RSA encryption");
    check(arithmetic::mod_pow(2790, 2753, 3233) == 65, "known RSA decryption");
    for (auto type : {RSA::Primality::Fermat, RSA::Primality::SolovayStrassen, RSA::Primality::MillerRabin}) {
        RSA rsa(type, big_float(".999999999"), 32);
        for (unsigned round = 0; round < 2; ++round) {
            const auto& k = rsa.keys();
            check(k.p != k.q && k.p * k.q == k.public_key.n, "RSA factors");
            check(arithmetic::bit_length(k.p) == 32 && arithmetic::bit_length(k.q) == 32, "RSA factor size");
            check((k.public_key.e * k.d) % k.phi == 1, "RSA inverse");
            check(k.d > arithmetic::sqrt_floor(k.public_key.n), "large RSA d");
            check(RSA::KeyGenerator::fermat_steps(k.p, k.q) >= (big_int(1) << 24), "Fermat effort bound");
            check(!WienerAttack::recover(k.public_key).d, "generated key resists Wiener");
            for (big_int m : std::vector<big_int>{0, 1, 42, k.p, k.q, k.public_key.n - 1})
                check(rsa.decrypt_integer(rsa.encrypt_integer(m)) == m, "RSA integer roundtrip including nonunits");
            for (unsigned size : {0, 1, 6, 7, 8, 32, 257}) {
                std::vector<std::uint8_t> bytes(size);
                for (unsigned i = 0; i < size; ++i) bytes[i] = static_cast<std::uint8_t>(i);
                if (size) bytes.back() = 0;
                check(rsa.decrypt(rsa.encrypt(bytes)) == bytes, "RSA byte roundtrip and zero preservation");
            }
            invalid([&] { rsa.encrypt_integer(k.public_key.n); });
            invalid([&] { rsa.decrypt_integer(-1); });
            invalid([&] { rsa.decrypt({0}); });
            rsa.regenerate();
        }
        RSA::KeyGenerator generator(type, big_float(".999999999"), 32);
        for (unsigned i = 0; i < 3; ++i) {
            auto k = generator.generate_vulnerable();
            auto attack = WienerAttack::recover(k.public_key);
            check(attack.d && *attack.d == k.d && *attack.phi == k.phi, "generated vulnerable key recovery");
            check(81 * k.d * k.d * k.d * k.d < k.public_key.n, "strict Wiener bound");
        }
    }
    invalid([] { RSA rsa(RSA::Primality::MillerRabin, big_float(".99"), 8); });
    invalid([] { WienerAttack::recover({0, 0}); });
}
} // namespace
int main() {
    try {
        test_big_float();
        test_arithmetic();
        std::cout << "Arithmetic: OK\n";
        primality();
        std::cout << "Primality: OK\n";
        rsa_and_attack();
        std::cout << "RSA and Wiener: OK\n";
        std::cout << checks << " checks passed\n";
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
