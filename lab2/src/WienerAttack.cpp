#include "crypto2/WienerAttack.hpp"
#include <stdexcept>

WienerResult WienerAttack::recover(const PublicKey& key) {
    if (key.n <= 1 || key.e <= 1 || key.e >= key.n)
        throw std::invalid_argument("require n > e > 1");
    WienerResult result;
    big_int key_e = key.e;
    big_int key_n = key.n;
    big_int h0 = 0;
    big_int h1 = 1;
    big_int d0 = 1;
    big_int d1 = 0;
    while (key_n != 0) {
        big_int quotient = key_e / key_n;
        big_int remainder = key_e % key_n;
        big_int h = quotient * h1 + h0;
        big_int d = quotient * d1 + d0;
        result.convergents.push_back({h, d});
        key_e = key_n;
        key_n = remainder;
        h0 = h1;
        h1 = h;
        d0 = d1;
        d1 = d;
        if (h == 0 || d == 0) continue;
        big_int product = key.e * d - 1;
        if (product % h != 0) continue;
        big_int phi = product / h;
        big_int sum = key.n - phi + 1;
        if (phi <= 0 || phi >= key.n || sum <= 0) continue;
        big_int discriminant = sum * sum - 4 * key.n;
        if (discriminant < 0) continue;
        big_int root = arithmetic::sqrt_floor(discriminant);
        if (root * root != discriminant || (sum + root) % 2 != 0) continue;
        big_int p = (sum + root) / 2;
        big_int q = (sum - root) / 2;
        if (p > 1 && q > 1 && p * q == key.n && (p - 1) * (q - 1) == phi) {
            result.d = d;
            result.phi = phi;
            result.p = p;
            result.q = q;
            return result;
        }
    }
    return result;
}
