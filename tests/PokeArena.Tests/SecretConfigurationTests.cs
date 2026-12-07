using Microsoft.Extensions.Configuration;
using PokeArena.Api.Shared.Configuration;

namespace PokeArena.Tests;

public sealed class SecretConfigurationTests
{
    [Fact]
    public void StartupFailsWhenRequiredSecretIsMissing()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "valid",
                ["Jwt:SigningKey"] = "test-signing-key-that-is-long-enough",
                ["Cache:Redis:Configuration"] = "localhost:6379"
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => RequiredSecretValidator.Validate(configuration));

        Assert.Contains("clave de firma de mensajes B2B", exception.Message);
        Assert.DoesNotContain("valid", exception.Message);
        Assert.DoesNotContain("test-signing-key", exception.Message);
    }

    [Fact]
    public void VersionedConfigurationFilesDoNotContainSecretValues()
    {
        var repositoryRoot = FindRepositoryRoot();
        var files = Directory.GetFiles(repositoryRoot, "appsettings*.json", SearchOption.AllDirectories)
            .Where(path => path.Contains($"{Path.DirectorySeparatorChar}src{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var content = File.ReadAllText(file);
            Assert.DoesNotContain("local_dev_password", content);
            Assert.DoesNotContain("SigningKey", content);
            Assert.DoesNotContain("Password=", content);
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PokeArena.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("No se encontro la raiz de PokeArena.slnx.");
    }
}
