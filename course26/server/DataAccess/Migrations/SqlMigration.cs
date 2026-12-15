using System.Security.Cryptography;
using System.Text;

namespace Course26.Server.DataAccess.Migrations;

public sealed record SqlMigration(int Version, string Name, string Sql)
{
    // A checkout with CRLF line endings must have the same checksum as an LF checkout.
    public string Checksum =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Sql.Replace("\r\n", "\n"))));
}
