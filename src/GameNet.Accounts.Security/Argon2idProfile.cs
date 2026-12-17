namespace GameNet.Accounts.Security;

internal sealed record Argon2idProfile(
    int MemorySizeKiB,
    int Iterations,
    int Parallelism)
{
    internal static Argon2idProfile Production { get; } = new(
        MemorySizeKiB: 65_536,
        Iterations: 3,
        Parallelism: 4);

    internal static Argon2idProfile Test { get; } = new(
        MemorySizeKiB: 8_192,
        Iterations: 2,
        Parallelism: 1);

    internal void Validate()
    {
        if (MemorySizeKiB is < 8_192 or > 262_144)
        {
            throw new InvalidDataException("Argon2id memory parameter is outside the allowed range.");
        }

        if (Iterations is < 2 or > 10)
        {
            throw new InvalidDataException("Argon2id iteration parameter is outside the allowed range.");
        }

        if (Parallelism is < 1 or > 8)
        {
            throw new InvalidDataException("Argon2id parallelism parameter is outside the allowed range.");
        }

        if (MemorySizeKiB < 8 * Parallelism)
        {
            throw new InvalidDataException("Argon2id memory parameter is too small for the selected parallelism.");
        }
    }
}
