#pragma once
#include "crypto2/arithmetic.hpp"
#include <cstdint>
#include <random>

// Random state belongs to this object, never to the stateless arithmetic service.
class Random {
  public:
    Random();
    explicit Random(std::uint64_t seed);
    big_int below(const big_int& exclusive_upper);
    big_int odd_with_bits(unsigned bits);

  private:
    std::mt19937_64 engine_;
};
