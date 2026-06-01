using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace MortgageLaw.EdcTracker.Services;

public class CredentialCipher
{
    private readonly IDataProtector _protector;

    public CredentialCipher(IDataProtectionProvider dp)
        => _protector = dp.CreateProtector("EncompassCredentials.v1");

    public byte[] Encrypt(string plaintext) => _protector.Protect(Encoding.UTF8.GetBytes(plaintext));

    public string Decrypt(byte[] ciphertext) => Encoding.UTF8.GetString(_protector.Unprotect(ciphertext));
}
