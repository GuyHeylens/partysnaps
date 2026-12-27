using Microsoft.AspNetCore.Identity;
using PartySnaps.Web.Data;

namespace PartySnaps.Web.Services;

/// <summary>Aanvaardt de bcrypt-hashes uit Supabase; bij de eerste login zet Identity ze om naar het eigen formaat.</summary>
public class SupabaseCompatiblePasswordHasher : PasswordHasher<AppUser>
{
    public override PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
    {
        if (!hashedPassword.StartsWith("$2"))
            return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
        return BCrypt.Net.BCrypt.Verify(providedPassword, hashedPassword)
            ? PasswordVerificationResult.SuccessRehashNeeded
            : PasswordVerificationResult.Failed;
    }
}
