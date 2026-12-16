#include "crypto2/random.hpp"
#include <stdexcept>

Random::Random() {
    std::random_device source;
    std::seed_seq seed{source(), source(), source(), source(), source(), source(), source(), source()};
    engine_.seed(seed);
}
Random::Random(std::uint64_t seed) : engine_(seed) {
}

big_int Random::below(const big_int& upper) {
    if (upper <= 0) throw std::invalid_argument("random upper bound must be positive");
    if (upper == 1) return 0;
    unsigned bits = arithmetic::bit_length(upper - 1);
    big_int mask = (big_int(1) << bits) - 1;
    while (true) {
        big_int value = 0;
        for (unsigned i = 0; i < bits; i += 64) {
            value <<= 64;
            value += engine_();
        }
        value &= mask;
        if (value < upper) return value;
    }
}
big_int Random::odd_with_bits(unsigned bits) {
    if (bits < 2) throw std::invalid_argument("at least 2 bits required");
    big_int value = below(big_int(1) << bits);
    value |= big_int(1) << (bits - 1);
    value |= 1;
    return value;
}
