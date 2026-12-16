namespace G54.BLL.Common.Validation;

/// <summary>Rules for a new password (docs/api/MY_PROFILE_CONTRACT.md, section 2.3).</summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    /// <summary>Returns every rule the password breaks; empty when it is acceptable.</summary>
    public static IReadOnlyList<string> Validate(string? newPassword, string? currentPassword, string? email)
    {
        _ = email;
        var errors = new List<string>();
        if (string.IsNullOrEmpty(newPassword))
        {
            errors.Add("Mật khẩu mới là bắt buộc.");
            return errors;
        }

        if (newPassword.Length < MinLength || newPassword.Length > MaxLength)
        {
            errors.Add($"Mật khẩu mới phải từ {MinLength} đến {MaxLength} ký tự.");
        }

        if (!newPassword.Any(char.IsUpper))
        {
            errors.Add("Mật khẩu mới phải có ít nhất một chữ viết hoa.");
        }

        if (!newPassword.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)))
        {
            errors.Add("Mật khẩu mới phải có ít nhất một ký tự đặc biệt.");
        }

        if (!string.IsNullOrEmpty(currentPassword) && string.Equals(newPassword, currentPassword, StringComparison.Ordinal))
        {
            errors.Add("Mật khẩu mới phải khác mật khẩu hiện tại.");
        }

        return errors;
    }
}
