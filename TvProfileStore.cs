using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

internal sealed class TvProfileStore
{
    private readonly string directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "InputBridge");

    public async Task<TvProfile?> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var file = File.OpenRead(Path.Combine(directory, "tv.json"));
            var profile = await JsonSerializer.DeserializeAsync<TvProfile>(file, cancellationToken: cancellationToken);
            if (profile is null || !TryParseAddress(profile.Address, out _) ||
                string.IsNullOrWhiteSpace(profile.ClientKey) ||
                profile.Certificate is not { Length: 64 } || !profile.Certificate.All(Uri.IsHexDigit))
                throw new JsonException("Invalid TV profile.");
            return profile;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public async Task SaveAsync(TvProfile profile, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $"tv-{Guid.NewGuid():N}.tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

            await using (var file = new FileStream(temporaryPath, options))
                await JsonSerializer.SerializeAsync(file, profile, cancellationToken: cancellationToken);
            File.Move(temporaryPath, Path.Combine(directory, "tv.json"), overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    public static bool TryParseAddress(string? text, [NotNullWhen(true)] out IPAddress? address)
    {
        if (IPAddress.TryParse(text, out address) && address.AddressFamily == AddressFamily.InterNetwork &&
            address.ToString() == text)
        {
            var bytes = address.GetAddressBytes();
            if (bytes[0] == 10 ||
                (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                (bytes[0] == 192 && bytes[1] == 168) ||
                (bytes[0] == 169 && bytes[1] == 254))
                return true;
        }

        address = null;
        return false;
    }
}
