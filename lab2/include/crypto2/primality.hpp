#pragma once
#include "crypto2/random.hpp"

class PrimalityTest {
  public:
    virtual ~PrimalityTest() = default;
    PrimalityTest(Random& random) : random_(random) {
    }
    virtual bool is_probable_prime(const big_int& prime_candidate, big_float probability) final;
    virtual bool iteration(const big_int& prime_candidate, const big_int& base) const = 0;
    unsigned rounds(big_float probability) const;
    static void validate_probability(big_float probability);

  protected:
    virtual big_float round_error() const = 0;
    virtual bool confirm(const big_int&, big_float) {
        return true;
    }
    Random& random_;
};
class FermatTest final : public PrimalityTest {
  public:
    using PrimalityTest::PrimalityTest;
    bool iteration(const big_int& prime_candidate, const big_int& base) const override;

  protected:
    big_float round_error() const override {
        return big_float("0.5");
    }
};
class SolovayStrassenTest final : public PrimalityTest {
  public:
    using PrimalityTest::PrimalityTest;
    bool iteration(const big_int& prime_candidate, const big_int& base) const override;

  protected:
    big_float round_error() const override {
        return big_float("0.5");
    }
};
class MillerRabinTest final : public PrimalityTest {
  public:
    using PrimalityTest::PrimalityTest;
    bool iteration(const big_int& prime_candidate, const big_int& base) const override;

  protected:
    big_float round_error() const override {
        return big_float("0.25");
    }
};
