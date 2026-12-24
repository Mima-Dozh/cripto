namespace Course26.ApplicationCore;

public interface IDhParameterStore
{
    DhParameters? GetDhParameters();
    DhParameters GetOrAddDhParameters(DhParameters parameters);
}
