using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameNet.Accounts.Server.Backups;
using Xunit;

namespace GameNet.Accounts.Server.Tests;

public sealed class BackupFileCryptographyTests
{
    private const string StrongPassword = "Backup Password 2026! Keep Separate";

    [Fact]
    public void ProtectAndUnprotect_RoundTripsPayload()
    {
        var original = new TestPayload("GameNet", 42, ["steam", "epic-games"]);

        var backup = BackupFileCryptography.Protect(original, StrongPassword);
        var restored = BackupFileCryptography.Unprotect<TestPayload>(backup, StrongPassword);

        Assert.Equal(original.Name, restored.Name);
        Assert.Equal(original.Count, restored.Count);
        Assert.Equal(original.Services, restored.Services);
    }

    [Fact]
    public void Unprotect_RejectsEnvelopeWithMissingEncodedFields()
    {
        var malformed = Encoding.UTF8.GetBytes(
            """{"formatVersion":1,"createdAtUtc":"2026-12-25T00:00:00Z"}""");

        Assert.Throws<InvalidDataException>(() =>
            BackupFileCryptography.Unprotect<TestPayload>(malformed, StrongPassword));
    }

    [Fact]
    public void Unprotect_RejectsWrongPassword()
    {
        var backup = BackupFileCryptography.Protect(
            new TestPayload("Sensitive", 1, ["zula"]),
            StrongPassword);

        Assert.Throws<CryptographicException>(() =>
            BackupFileCryptography.Unprotect<TestPayload>(
                backup,
                "This is not the correct backup password"));
    }

    [Fact]
    public void Unprotect_RejectsTamperedCiphertext()
    {
        var backup = BackupFileCryptography.Protect(
            new TestPayload("Sensitive", 9, ["steam"]),
            StrongPassword);

        using var document = JsonDocument.Parse(backup);
        var root = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(backup)!;
        var currentCiphertext = root["ciphertext"].GetString()!;
        var changed = (currentCiphertext[0] == 'A' ? "B" : "A") + currentCiphertext[1..];
        root["ciphertext"] = JsonDocument.Parse(JsonSerializer.Serialize(changed)).RootElement.Clone();
        var tampered = JsonSerializer.SerializeToUtf8Bytes(root);

        Assert.Throws<CryptographicException>(() =>
            BackupFileCryptography.Unprotect<TestPayload>(tampered, StrongPassword));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    public void Protect_RejectsShortBackupPassword(string password)
    {
        Assert.Throws<ArgumentException>(() =>
            BackupFileCryptography.Protect(new TestPayload("x", 1, []), password));
    }

    private sealed record TestPayload(
        string Name,
        int Count,
        IReadOnlyList<string> Services);
}
