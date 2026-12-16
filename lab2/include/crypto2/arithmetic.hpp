#pragma once
#include <boost/multiprecision/cpp_int.hpp>
#include <boost/multiprecision/cpp_dec_float.hpp>
#include <cstdint>
#include <vector>

using big_int = boost::multiprecision::cpp_int;
using big_float = boost::multiprecision::cpp_dec_float_100;
struct Bezout {
    big_int gcd;
    big_int x;
    big_int y;
};
struct PrimePower {
    big_int prime;
    unsigned exponent;
};
namespace arithmetic {
namespace gcd {
big_int euclidean(big_int a, big_int b);
Bezout extended(big_int a, big_int b);
big_int binary(big_int a, big_int b);
} // namespace gcd

namespace euler_phi {
big_int definition(const big_int& n);
big_int factorization(const big_int& n);
big_float fourier_raw(const big_int& n);
big_int fourier(const big_int& n);
} // namespace euler_phi

big_int abs(big_int a);
big_int mod(big_int a, const big_int& n);
big_int mod_pow(big_int a, big_int exponent, const big_int& modulus);
big_int inverse(const big_int& a, const big_int& modulus);
int jacobi(big_int a, big_int n);
int legendre(const big_int& a, const big_int& prime);
std::vector<PrimePower> factor(big_int n);
big_int carmichael(const big_int& n);
big_int sqrt_floor(const big_int& n);
unsigned bit_length(big_int n);
} // namespace arithmetic
