using Course26.ApplicationCore;

namespace Course26.Server.DataAccess;

public sealed partial class Database : IDhParameterStore
{
    public DhParameters? GetDhParameters()
    {
        var row = Query("SELECT modulus_hex, generator_hex FROM dh_parameters WHERE id=1")
            .SingleOrDefault();
        return row == null ? null : new(
            row["modulus_hex"]!.GetValue<string>(),
            row["generator_hex"]!.GetValue<string>()
        );
    }

    public DhParameters GetOrAddDhParameters(DhParameters parameters)
    {
        using var transaction = connection.BeginTransaction(deferred: false);
        Query(
            "INSERT INTO dh_parameters(id,modulus_hex,generator_hex) VALUES(1,?,?) "
                + "ON CONFLICT(id) DO NOTHING",
            parameters.ModulusHex,
            parameters.GeneratorHex
        );
        var stored = GetDhParameters()
            ?? throw new InvalidOperationException("DH parameters were not persisted");
        transaction.Commit();
        return stored;
    }
}
