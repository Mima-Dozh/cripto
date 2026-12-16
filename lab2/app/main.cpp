#include "crypto2/rsa.hpp"
#include "crypto2/WienerAttack.hpp"
#include <iomanip>
#include <limits>
#include <iostream>
#include <stdexcept>
#include <string>

namespace {
RSA::Primality kind(const std::string& name) {
    if (name == "fermat") return RSA::Primality::Fermat;
    if (name == "solovay") return RSA::Primality::SolovayStrassen;
    if (name == "miller") return RSA::Primality::MillerRabin;
    throw std::invalid_argument("test: fermat | solovay | miller");
}
std::unique_ptr<PrimalityTest> test(RSA::Primality type, Random& random) {
    if (type == RSA::Primality::Fermat) return std::make_unique<FermatTest>(random);
    if (type == RSA::Primality::SolovayStrassen) return std::make_unique<SolovayStrassenTest>(random);
    return std::make_unique<MillerRabinTest>(random);
}
void print_attack(const PublicKey& key) {
    auto result = WienerAttack::recover(key);
    std::cout << "Wiener attack: n=" << key.n << ", e=" << key.e << "\nConvergents k/d:\n";
    for (const auto& item : result.convergents)
        std::cout << item.numerator << '/' << item.denominator << '\n';
    if (result.d) std::cout << "Recovered d=" << *result.d << ", phi=" << *result.phi
                            << ", p=" << *result.p << ", q=" << *result.q << '\n';
    else std::cout << "No vulnerable key recovered.\n";
}
void rsa_demo(RSA::Primality type, unsigned bits, const std::string& text) {
    RSA rsa(type, big_float("0.999999"), bits);
    const auto& key = rsa.keys();
    std::cout << "n=" << key.public_key.n << "\ne=" << key.public_key.e << "\nd=" << key.d
              << "\np=" << key.p << "\nq=" << key.q << "\nphi=" << key.phi
              << "\nFermat increments=" << RSA::KeyGenerator::fermat_steps(key.p, key.q)
              << "; required >= " << (big_int(1) << (bits - 8)) << '\n';
    std::vector<std::uint8_t> source(text.begin(), text.end());
    auto cipher = rsa.encrypt(source);
    std::cout << "Plaintext: " << text << "\nCiphertext blocks:\n";
    for (const auto& block : cipher) std::cout << block << '\n';
    auto restored = rsa.decrypt(cipher);
    if (restored != source) throw std::runtime_error("RSA round trip failed");
    std::cout << "Recovered: " << std::string(restored.begin(), restored.end()) << "\nRound trip: OK\n";
    print_attack(key.public_key);
    big_int previous = key.public_key.n;
    rsa.regenerate();
    std::cout << "Regenerated modulus=" << rsa.keys().public_key.n << "\nChanged: "
              << (previous != rsa.keys().public_key.n) << '\n';
}
void demo() {
    std::cout << "1. Stateless arithmetic service\n";
    auto bezout = arithmetic::gcd::extended(-240, 46);
    std::cout << "gcd(-240,46)=" << arithmetic::gcd::euclidean(-240, 46)
              << "; binary=" << arithmetic::gcd::binary(-240, 46)
              << "; Bezout: x=" << bezout.x << ", y=" << bezout.y << ", gcd=" << bezout.gcd << '\n';
    std::cout << "Legendre(5,11)=" << arithmetic::legendre(5, 11)
              << "; Jacobi(5,21)=" << arithmetic::jacobi(5, 21)
              << "; 4^13 mod 497=" << arithmetic::mod_pow(4, 13, 497) << '\n';
    std::cout << "n  phi(definition)  phi(factors)  phi(Fourier, rounded)  Fourier raw  lambda(n)\n";

    for (unsigned n : {1, 2, 8, 9, 12, 36, 100, 561})
        std::cout << n << "  " << arithmetic::euler_phi::definition(n) << "  " << arithmetic::euler_phi::factorization(n)
                  << "  " << arithmetic::euler_phi::fourier(n) << "  " << std::setprecision(std::numeric_limits<big_float>::digits10)
                  << arithmetic::euler_phi::fourier_raw(n) << "  " << arithmetic::carmichael(n) << '\n';
    std::cout << "\n2. Primality tests (confidence parameter 0.999999)\n"
              << "Fermat is screened then confirmed by Miller-Rabin; pure Fermat has no universal error bound.\n";
    Random random(2627);
    for (const std::string name : {"fermat", "solovay", "miller"}) {
        auto tester = test(kind(name), random);
        std::cout << name << ", rounds=" << tester->rounds(big_float("0.999999")) << '\n';
        for (const big_int n : {big_int(1), big_int(2), big_int(97), big_int(561), big_int(1105), big_int(1729), big_int(104729)})
            std::cout << "  " << n << ": " << (tester->is_probable_prime(n, big_float("0.999999")) ? "probable prime" : "composite") << '\n';
    }
    FermatTest fermat(random);
    std::cout << "Pure Fermat round: n=561, a=2 -> " << fermat.iteration(561, 2) << " (a Carmichael false positive)\n";
    std::cout << "\n3. RSA (128-bit prime candidates, educational textbook encoding)\n";
    rsa_demo(RSA::Primality::MillerRabin, 128, "Лабораторная работа 2: RSA");
    std::cout << "\n4. Wiener attack and generated vulnerable keys\n";
    print_attack({90581, 17993});
    RSA::KeyGenerator generator(RSA::Primality::MillerRabin, big_float("0.999999"), 64);
    for (int i = 0; i < 3; ++i) {
        auto key = generator.generate_vulnerable();
        std::cout << "Vulnerable key " << i + 1 << ": actual d=" << key.d << ", phi=" << key.phi << '\n';
        auto result = WienerAttack::recover(key.public_key);
        if (!result.d || *result.d != key.d || *result.phi != key.phi)
            throw std::runtime_error("Wiener recovery failed");
        big_int cipher = arithmetic::mod_pow(42, key.public_key.e, key.public_key.n);
        if (arithmetic::mod_pow(cipher, *result.d, key.public_key.n) != 42)
            throw std::runtime_error("recovered exponent failed");
        print_attack(key.public_key);
        std::cout << "Decryption with recovered d: OK\n";
    }
}
} // namespace
int main(int argc, char** argv) {
    try {
        std::string command = argc > 1 ? argv[1] : "demo";
        if (command == "demo" && argc <= 2) {
            demo();
            return 0;
        }
        if (command == "prime" && argc == 5) {
            Random random;
            auto tester = test(kind(argv[2]), random);
            big_float probability(argv[4]);
            if (std::string(argv[2]) == "fermat") std::cout << "Fermat + Miller-Rabin confirmation\n";
            std::cout << (tester->is_probable_prime(big_int(argv[3]), probability) ? "probable prime" : "composite") << '\n';
            return 0;
        }
        if (command == "wiener" && argc == 4) {
            print_attack({big_int(argv[2]), big_int(argv[3])});
            return 0;
        }
        if (command == "rsa" && argc == 5) {
            std::size_t consumed = 0;
            unsigned long bits = std::stoul(argv[3], &consumed);
            if (consumed != std::string(argv[3]).size() || bits > 4096) throw std::invalid_argument("invalid bits");
            rsa_demo(kind(argv[2]), static_cast<unsigned>(bits), argv[4]);
            return 0;
        }
        std::cerr << "Usage:\n  lab2 demo\n  lab2 prime fermat|solovay|miller N PROBABILITY\n"
                  << "  lab2 rsa fermat|solovay|miller PRIME_BITS TEXT\n  lab2 wiener N E\n";
        return 1;
    } catch (const std::exception& error) {
        std::cerr << "Error: " << error.what() << '\n';
        return 1;
    }
}
