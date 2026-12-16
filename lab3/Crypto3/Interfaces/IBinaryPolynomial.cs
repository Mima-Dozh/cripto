using System.Numerics;

namespace Crypto3;

public interface IBinaryPolynomial
{
    IReadOnlyList<(BigInteger Polynomial, int Count)> Factor(BigInteger polynomial);
}
