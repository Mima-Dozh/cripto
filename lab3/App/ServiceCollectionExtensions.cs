using Crypto3;
using Microsoft.Extensions.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddLab3(this IServiceCollection services)
    {
        services.AddSingleton<IField, GaloisField256>();
        services.AddSingleton<IBinaryPolynomial, BinaryPolynomial>();
        services.AddSingleton<ICryptoFactory, CryptoFactory>();
        services.AddTransient<Demo>();
        services.AddTransient<LabApplication>();
        return services;
    }
}
