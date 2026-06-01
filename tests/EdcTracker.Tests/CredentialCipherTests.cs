using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class CredentialCipherTests
{
    private static CredentialCipher NewCipher() => new(new EphemeralDataProtectionProvider());

    [Fact]
    public void Encrypt_then_decrypt_round_trips_utf8()
    {
        var c = NewCipher();
        var plain = "client-secret-with-Ünïcôdé-and-symbols-!@#$%";
        var cipher = c.Encrypt(plain);
        cipher.Length.Should().BeGreaterThan(0);
        cipher.Should().NotEqual(System.Text.Encoding.UTF8.GetBytes(plain));
        c.Decrypt(cipher).Should().Be(plain);
    }

    [Fact]
    public void Decrypt_throws_CryptographicException_for_garbage_bytes()
    {
        var c = NewCipher();
        var garbage = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var act = () => c.Decrypt(garbage);
        act.Should().Throw<CryptographicException>();
    }
}
