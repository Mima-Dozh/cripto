namespace Course26.ApplicationCore;

public interface IServerSecurity
{
    string RandomId(int bytes = 16);
    string Digest(string value);
    DhParameters NewDhParameters { get; }
    DhParameters LegacyDhParameters { get; }
    void PublicValid(string value, string modulusHex);
}
