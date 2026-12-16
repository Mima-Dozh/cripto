using Microsoft.Extensions.DependencyInjection;

using var provider = new ServiceCollection().AddLab3().BuildServiceProvider(
    new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
return await provider.GetRequiredService<LabApplication>().RunAsync(args);
