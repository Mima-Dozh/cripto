#include "crypto2/arithmetic.hpp"
#include <stdexcept>
#include <utility>

using namespace boost::multiprecision;

namespace {
const big_float pi = acos(-big_float("1.0"));
} // namespace

big_int arithmetic::abs(big_int a) {
    return a < 0 ? -a : a;
}
big_int arithmetic::mod(big_int a, const big_int& n) {
    if (n <= 0) throw std::invalid_argument("modulus must be positive");
    a %= n;
    return a < 0 ? big_int(a + n) : a;
}

big_int arithmetic::gcd::euclidean(big_int a, big_int b) {
    return b ? gcd::euclidean(b, a % b) : abs(a);
}
Bezout arithmetic::gcd::extended(big_int a, big_int b) {
    big_int r0 = abs(a);
    big_int r1 = abs(b);
    big_int x0 = 1;
    big_int x1 = 0;
    big_int y0 = 0;
    big_int y1 = 1;
    while (r1 != 0) {
        big_int q = r0 / r1;
        big_int r = r0 - q * r1;
        big_int x = x0 - q * x1;
        big_int y = y0 - q * y1;
        r0 = r1;
        r1 = r;
        x0 = x1;
        x1 = x;
        y0 = y1;
        y1 = y;
    }
    return {r0, a < 0 ? big_int(-x0) : x0, b < 0 ? big_int(-y0) : y0};
}
big_int arithmetic::gcd::binary(big_int a, big_int b) {
    a = abs(a);
    b = abs(b);
    if (a == 0) return b;
    if (b == 0) return a;

    if ((a & 1) == 0 && (b & 1) == 0) return gcd::binary(a >> 1, b >> 1) << 1;

    if ((a & 1) == 0) return gcd::binary(a >> 1, b);
    if ((b & 1) == 0) return gcd::binary(a, b >> 1);

    if (a < b) std::swap(a, b);
    return gcd::binary((a - b) >> 1, b);
}

big_int arithmetic::mod_pow(big_int a, big_int exponent, const big_int& modulus) {
    if (exponent < 0) throw std::invalid_argument("negative exponent");

    a = mod(a, modulus);
    if (exponent == 0) return mod(1, modulus);

    return mod_pow(a * a, exponent >> 1, modulus) * (exponent & 1 ? a : 1) % modulus;
}
big_int arithmetic::inverse(const big_int& a, const big_int& modulus) {
    if (modulus <= 1) throw std::invalid_argument("inverse modulus must exceed 1");
    auto result = gcd::extended(a, modulus);
    if (result.gcd != 1) throw std::invalid_argument("inverse does not exist");
    return mod(result.x, modulus);
}
int arithmetic::jacobi(big_int a, big_int n) {
    if (n <= 0 || (n & 1) == 0) throw std::invalid_argument("Jacobi denominator must be positive and odd");

    a = mod(a, n);

    int sign = 1;
    while (a != 0) {
        big_int t = 0;
        while ((a & 1) == 0) {
            a >>= 1;
            t++;
        }
        if (t & 1) {
            big_int r = n % 8;
            if (r == 3 || r == 5) sign = -sign;
        }

        std::swap(a, n);
        if (a % 4 == 3 && n % 4 == 3) sign = -sign;
        a %= n;
    }
    return n == 1 ? sign : 0;
}

int arithmetic::legendre(const big_int& a, const big_int& prime) {
    if (prime < 3 || (prime & 1) == 0) throw std::invalid_argument("Legendre denominator must be an odd prime");
    for (big_int divisor = 3; divisor * divisor <= prime; divisor += 2)
        if (prime % divisor == 0)
            throw std::invalid_argument("Legendre denominator must be an odd prime");
    return jacobi(a, prime);
}
std::vector<PrimePower> arithmetic::factor(big_int n) {
    if (n < 1) throw std::invalid_argument("factorization requires n >= 1");
    std::vector<PrimePower> result;
    for (big_int p = 2; p * p <= n; p = (p == 2 ? big_int(3) : big_int(p + 2))) {
        unsigned exponent = 0;
        while (n % p == 0) {
            n /= p;
            ++exponent;
        }
        if (exponent) result.push_back({p, exponent});
    }
    if (n > 1) result.push_back({n, 1});
    return result;
}
big_int arithmetic::euler_phi::definition(const big_int& n) {
    if (n < 1) throw std::invalid_argument("phi requires n >= 1");
    big_int count = 0;
    for (big_int k = 1; k <= n; ++k)
        if (gcd::euclidean(k, n) == 1) ++count;
    return count;
}
big_int arithmetic::euler_phi::factorization(const big_int& n) {
    big_int result = n;
    for (const auto& item : factor(n)) result = result / item.prime * (item.prime - 1);
    return result;
}
big_float arithmetic::euler_phi::fourier_raw(const big_int& n) {
    if (n < 1) throw std::invalid_argument("Fourier phi requires n >= 1");
    const big_float denominator = n.convert_to<big_float>();
    big_float sum = 0;
    big_float correction = 0;
    for (big_int k = 1; k <= n; ++k) {
        big_float value = gcd::euclidean(k, n).convert_to<big_float>() * cos(2 * pi * k.convert_to<big_float>() / denominator);
        big_float corrected = value - correction;
        big_float next = sum + corrected;
        correction = (next - sum) - corrected;
        sum = next;
    }
    return sum;
}
big_int arithmetic::euler_phi::fourier(const big_int& n) {
    return round(fourier_raw(n)).convert_to<big_int>();
}
big_int arithmetic::carmichael(const big_int& n) {
    big_int result = 1;
    for (const auto& item : factor(n)) {
        big_int component = 1;
        if (item.prime == 2 && item.exponent >= 3) component <<= (item.exponent - 2);
        else {
            component = item.prime - 1;
            for (unsigned i = 1; i < item.exponent; ++i) component *= item.prime;
        }
        result = result / gcd::euclidean(result, component) * component;
    }
    return result;
}
unsigned arithmetic::bit_length(big_int n) {
    n = abs(n);
    unsigned bits = 0;
    while (n != 0) {
        n >>= 1;
        ++bits;
    }
    return bits;
}
big_int arithmetic::sqrt_floor(const big_int& n) {
    if (n < 0) throw std::invalid_argument("square root of negative integer");
    if (n < 2) return n;
    big_int x = big_int(1) << ((bit_length(n) + 1) / 2);
    while (true) {
        big_int y = (x + n / x) / 2;
        if (y >= x) return x;
        x = y;
    }
}
