using System.Numerics;
using Course26.ApplicationCore;
using Course26.Infrastructure;
using Course26.Server.DataAccess;

static class DhChecks
{
    public static void Run(string directory)
    {
        using var store = new Database(directory);
        var configuration = new DiffieHellmanConfiguration(store);
        var parameters = configuration.Parameters;
        var security = new Security(configuration);
        var p = new BigInteger(Convert.FromHexString(parameters.ModulusHex), true, true);
        var g = BigInteger.Parse("0" + parameters.GeneratorHex,
            System.Globalization.NumberStyles.HexNumber);
        if (p.GetBitLength() != 2048 || parameters == security.LegacyDhParameters)
            throw new Exception("Expected a freshly generated 2048-bit group");
        var q = (p - 1) / 2;
        if (g < 2 || g > p - 2 || BigInteger.ModPow(g, q, p) != 1)
            throw new Exception("Invalid subgroup generator");
        var a = BigInteger.ModPow(g, 1234567, p);
        var b = BigInteger.ModPow(g, 7654321, p);
        if (BigInteger.ModPow(b, 1234567, p) != BigInteger.ModPow(a, 7654321, p))
            throw new Exception("DH agreement mismatch");
        security.PublicValid(Convert.ToHexString(a.ToByteArray(true, true)).PadLeft(512, '0'), parameters.ModulusHex);
        foreach (var invalid in new[] { BigInteger.Zero, BigInteger.One, p - 1, p })
        {
            bool rejected = false;
            try
            {
                security.PublicValid(Convert.ToHexString(invalid.ToByteArray(true, true)).PadLeft(512, '0'), parameters.ModulusHex);
            }
            catch (ChatException) { rejected = true; }
            if (!rejected) throw new Exception("Invalid public key accepted");
        }
        if (new DiffieHellmanConfiguration(store).Parameters != parameters)
            throw new Exception("Parameters changed after reload");
        security.PublicValid("4".PadLeft(512, '0'), security.LegacyDhParameters.ModulusHex);
        using (var db = new Database(directory))
        {
            db.CreateRoom("generated", "alice", "bob", "Twofish", "CBC", "PKCS7",
                parameters.ModulusHex, parameters.GeneratorHex);
        }
        using (var reopened = new Database(directory))
        {
            if (new DiffieHellmanConfiguration(reopened).Parameters != parameters)
                throw new Exception("Database reload changed DH parameters");
            var room = reopened.FindRoom("generated").Single();
            if (room["dhModulus"]!.GetValue<string>() != parameters.ModulusHex
                || room["dhGenerator"]!.GetValue<string>() != parameters.GeneratorHex)
                throw new Exception("Room parameters not persisted");
        }
        Console.WriteLine("DH: generated safe group, public-key validation, shared secret, persisted parameters, room persistence and legacy compatibility: OK");
    }
}
