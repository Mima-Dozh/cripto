#include "crypto2/primality.hpp"
#include <stdexcept>

void PrimalityTest::validate_probability(big_float probability) {
    if (!(probability >= big_float("0.5") && probability < 1))
        throw std::invalid_argument("probability must lie in [0.5, 1)");
}
unsigned PrimalityTest::rounds(big_float probability) const {
    validate_probability(probability);
    unsigned count = 0;
    big_float error = 1;
    do {
        ++count;
        error *= round_error();
    } while (error > 1 - probability);
    return count;
}
bool PrimalityTest::is_probable_prime(const big_int& prime_candidate, big_float probability) {
    unsigned count = rounds(probability);
    if (prime_candidate < 2) return false;
    if (prime_candidate == 2 || prime_candidate == 3) return true;
    if ((prime_candidate & 1) == 0) return false;
    for (unsigned i = 0; i < count; ++i) {
        big_int base = 2 + random_.below(prime_candidate - 3);
        if (!iteration(prime_candidate, base)) return false;
    }
    return confirm(prime_candidate, probability);
}
bool FermatTest::iteration(const big_int& prime_candidate, const big_int& base) const {
    return arithmetic::gcd::euclidean(base, prime_candidate) == 1 && arithmetic::mod_pow(base, prime_candidate - 1, prime_candidate) == 1;
}
bool SolovayStrassenTest::iteration(const big_int& prime_candidate, const big_int& base) const {
    if (arithmetic::gcd::euclidean(base, prime_candidate) != 1) return false;
    int symbol = arithmetic::jacobi(base, prime_candidate);
    return arithmetic::mod_pow(base, (prime_candidate - 1) / 2, prime_candidate) == arithmetic::mod(symbol, prime_candidate);
}
bool MillerRabinTest::iteration(const big_int& prime_candidate, const big_int& base) const {
    if (arithmetic::gcd::euclidean(base, prime_candidate) != 1) return false;
    big_int d = prime_candidate - 1;
    unsigned s = 0;
    while ((d & 1) == 0) {
        d >>= 1;
        ++s;
    }
    big_int x = arithmetic::mod_pow(base, d, prime_candidate);
    if (x == 1 || x == prime_candidate - 1) return true;

    for (unsigned r = 1; r < s; ++r) {
        x = x * x % prime_candidate;
        if (x == prime_candidate - 1) return true;
    }
    return false;
}
