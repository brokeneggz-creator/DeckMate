using System.Security.Cryptography;
using System.Text;

namespace DeckMate.Core;

/// <summary>Simple hash for the shared admin password gate — a soft PIN against casual access, not a security boundary.</summary>
public static class PasswordHasher
{
    public static string Hash(string password) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(password)));

    public static bool Verify(string password, string hash) => Hash(password) == hash;
}
