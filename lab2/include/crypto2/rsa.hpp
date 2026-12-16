#pragma once
#include "crypto2/primality.hpp"
#include <memory>

struct PublicKey {
    big_int n;
    big_int e;
};
struct KeyPair {
    PublicKey public_key;
    big_int d;
    big_int p;
    big_int q;
    big_int phi;
};
class RSA {
  public:
    enum class Primality { Fermat, SolovayStrassen, MillerRabin };
    class KeyGenerator {
      public:
        KeyGenerator(Primality test, big_float probability, unsigned prime_bits);
        KeyGenerator(const KeyGenerator&) = delete;
        KeyGenerator& operator=(const KeyGenerator&) = delete;
        KeyGenerator(KeyGenerator&&) = delete;
        KeyGenerator& operator=(KeyGenerator&&) = delete;
        KeyPair generate();
        KeyPair generate_vulnerable();
        static big_int fermat_steps(const big_int& p, const big_int& q);
        unsigned prime_bits() const {
            return bits_;
        }

      private:
        big_int prime();
        Random random_;
        std::unique_ptr<PrimalityTest> test_;
        big_float probability_;
        unsigned bits_;
    };
    RSA(Primality test, big_float probability, unsigned prime_bits);
    void regenerate();
    const KeyPair& keys() const {
        return keys_;
    }
    big_int encrypt_integer(const big_int& message) const;
    big_int decrypt_integer(const big_int& ciphertext) const;
    std::vector<big_int> encrypt(const std::vector<std::uint8_t>& bytes) const;
    std::vector<std::uint8_t> decrypt(const std::vector<big_int>& ciphertext) const;

  private:
    KeyGenerator generator_;
    KeyPair keys_;
};
