#pragma once
#include "crypto2/rsa.hpp"
#include <optional>
#include <vector>

struct Convergent {
    big_int numerator;
    big_int denominator;
};
struct WienerResult {
    std::optional<big_int> d;
    std::optional<big_int> phi;
    std::optional<big_int> p;
    std::optional<big_int> q;
    std::vector<Convergent> convergents;
};
class WienerAttack {
  public:
    static WienerResult recover(const PublicKey& key);
};
