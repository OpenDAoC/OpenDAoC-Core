using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using Newtonsoft.Json;

namespace DOL.GS;

internal static class AccountRecoveryService
{
    private static readonly Logging.Logger Log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
    private static readonly HttpClient HttpClient = new();

    private const string PendingEmailKey = "bt_pending_email";
    private const string EmailVerifyHashKey = "bt_email_verify_code_hash";
    private const string EmailVerifyExpiresKey = "bt_email_verify_expires_utc";
    private const string EmailVerifiedAtKey = "bt_email_verified_utc";
    private const string PasswordResetHashKey = "bt_password_reset_code_hash";
    private const string PasswordResetExpiresKey = "bt_password_reset_expires_utc";

    private const int EmailVerificationMinutes = 15;
    private const int PasswordResetMinutes = 15;
    private const int RecoverySendCooldownSeconds = 60;
    private const int RecoveryConfirmCooldownSeconds = 5;
    private const int MaxCodeAttempts = 5;
    private const string EmailVerifyAttemptsKey = "bt_email_verify_attempts";
    private const string PasswordResetAttemptsKey = "bt_password_reset_attempts";
    private const string CloudflareEmailSendEndpointFormat = "https://api.cloudflare.com/client/v4/accounts/{0}/email/sending/send";

    public static bool RequiresVerifiedEmail(DbAccount account)
    {
        if (!Properties.REQUIRE_VERIFIED_RECOVERY_EMAIL)
        {
            return false;
        }

        if (account == null)
        {
            return true;
        }

        return string.IsNullOrWhiteSpace(account.Mail) || !HasVerifiedEmail(account);
    }

    public static string GetMaskedPendingOrVerifiedEmail(DbAccount account)
    {
        string email = GetCustomParam(account, PendingEmailKey);
        if (string.IsNullOrWhiteSpace(email))
        {
            email = account?.Mail;
        }

        return MaskEmail(email);
    }

    public static (bool RequiresEmailVerification, string MaskedEmail) GetRecoveryStatus(string accountName)
    {
        string normalizedAccountName = accountName?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedAccountName))
        {
            return (Properties.REQUIRE_VERIFIED_RECOVERY_EMAIL, string.Empty);
        }

        string mail = string.Empty;
        string pendingEmail = string.Empty;
        string verifiedAt = string.Empty;

        GameServer.Database.ExecuteReader(@"
SELECT
    a.`Mail`,
    pending.`Value` AS PendingEmail,
    verified.`Value` AS VerifiedAt
FROM `Account` a
LEFT JOIN `AccountXCustomParam` pending
    ON pending.`Name` = a.`Name` AND pending.`KeyName` = @pendingEmailKey
LEFT JOIN `AccountXCustomParam` verified
    ON verified.`Name` = a.`Name` AND verified.`KeyName` = @verifiedAtKey
WHERE a.`Name` = @accountName
LIMIT 1;",
            new List<QueryParameter>
            {
                new("@accountName", normalizedAccountName, typeof(string)),
                new("@pendingEmailKey", PendingEmailKey, typeof(string)),
                new("@verifiedAtKey", EmailVerifiedAtKey, typeof(string))
            },
            reader =>
            {
                if (!reader.Read())
                {
                    return;
                }

                mail = reader["Mail"] == DBNull.Value ? string.Empty : Convert.ToString(reader["Mail"]);
                pendingEmail = reader["PendingEmail"] == DBNull.Value ? string.Empty : Convert.ToString(reader["PendingEmail"]);
                verifiedAt = reader["VerifiedAt"] == DBNull.Value ? string.Empty : Convert.ToString(reader["VerifiedAt"]);
            });

        return BuildRecoveryStatus(mail, pendingEmail, verifiedAt);
        }

        internal static (bool RequiresEmailVerification, string MaskedEmail) BuildRecoveryStatus(
            string mail,
            string pendingEmail,
            string verifiedAt)
        {
        string maskedEmailSource = string.IsNullOrWhiteSpace(pendingEmail) ? mail : pendingEmail;
        bool requiresVerification = Properties.REQUIRE_VERIFIED_RECOVERY_EMAIL &&
            (string.IsNullOrWhiteSpace(mail) || string.IsNullOrWhiteSpace(verifiedAt));

        return (requiresVerification, MaskEmail(maskedEmailSource));
    }

    public static async Task<(bool Success, string Error, int CooldownSeconds, string MaskedEmail)> StartEmailVerificationAsync(DbAccount account, string email)
    {
        if (account == null)
        {
            return (false, "Account not found.", 0, string.Empty);
        }

        string normalizedEmail;
        try
        {
            normalizedEmail = NormalizeEmail(email);
        }
        catch
        {
            return (false, "Enter a valid email address.", 0, string.Empty);
        }

        if (IsEmailTakenByAnotherAccount(account, normalizedEmail))
        {
            return (false, "That email is already taken by another account.", 0, GetMaskedPendingOrVerifiedEmail(account));
        }

        int cooldownSeconds = GetCooldownSeconds(GetEmailSendCooldownKey(account.Name));
        if (cooldownSeconds > 0)
        {
            return (false, $"Wait {cooldownSeconds}s before requesting another code.", cooldownSeconds, GetMaskedPendingOrVerifiedEmail(account));
        }

        string code = GenerateCode();
        DateTime expiresAt = DateTime.UtcNow.AddMinutes(EmailVerificationMinutes);

        SetCustomParam(account, PendingEmailKey, normalizedEmail);
        SetCustomParam(account, EmailVerifyHashKey, HashCode("email-verify", account.Name, code));
        SetCustomParam(account, EmailVerifyExpiresKey, expiresAt.ToString("o"));
        SetCustomParam(account, EmailVerifyAttemptsKey, "0");
        GameServer.Database.SaveObject(account);

        bool sent = await SendEmailAsync(
            normalizedEmail,
            "Blackthorn email verification",
            BuildRecoveryEmailHtml(
                eyebrow: "Recovery Setup",
                title: "Verify your email",
                intro: "A verified recovery email is now required to enter the realm and recover your Blackthorn account.",
                codeLabel: "Verification Code",
                code: code,
                expiryMinutes: EmailVerificationMinutes,
                closing: "Enter this code in the launcher to finish verifying your email address."));

        if (!sent)
        {
            return (false, "Could not send verification email right now.", 0, GetMaskedPendingOrVerifiedEmail(account));
        }

        StartCooldown(GetEmailSendCooldownKey(account.Name), RecoverySendCooldownSeconds);
        return (true, string.Empty, RecoverySendCooldownSeconds, GetMaskedPendingOrVerifiedEmail(account));
    }

    public static (bool Success, string Error) ConfirmEmailVerification(DbAccount account, string code)
    {
        if (account == null)
        {
            return (false, "Account not found.");
        }

        int confirmCooldown = GetCooldownSeconds(GetEmailConfirmCooldownKey(account.Name));
        if (confirmCooldown > 0)
        {
            return (false, $"Wait {confirmCooldown}s before trying another code.");
        }

        if (!TryValidateCode(account, EmailVerifyHashKey, EmailVerifyExpiresKey, EmailVerifyAttemptsKey, "email-verify", code, out string error))
        {
            StartCooldown(GetEmailConfirmCooldownKey(account.Name), RecoveryConfirmCooldownSeconds);
            return (false, error);
        }

        RemoveCustomParam(account, EmailVerifyAttemptsKey);
        string pendingEmail = GetCustomParam(account, PendingEmailKey);
        if (string.IsNullOrWhiteSpace(pendingEmail))
        {
            return (false, "No pending email verification was found.");
        }

        if (IsEmailTakenByAnotherAccount(account, pendingEmail))
        {
            RemoveCustomParam(account, PendingEmailKey);
            RemoveCustomParam(account, EmailVerifyHashKey);
            RemoveCustomParam(account, EmailVerifyExpiresKey);
            GameServer.Database.SaveObject(account);
            return (false, "That email is already taken by another account.");
        }

        account.Mail = pendingEmail;
        SetCustomParam(account, EmailVerifiedAtKey, DateTime.UtcNow.ToString("o"));
        RemoveCustomParam(account, PendingEmailKey);
        RemoveCustomParam(account, EmailVerifyHashKey);
        RemoveCustomParam(account, EmailVerifyExpiresKey);
        GameServer.Database.SaveObject(account);
        return (true, string.Empty);
    }

    public static async Task<(bool Success, string Error, int CooldownSeconds)> StartPasswordResetAsync(string identifier)
    {
        DbAccount account = FindAccountByIdentifier(identifier);
        if (account == null || RequiresVerifiedEmail(account))
        {
            return (true, string.Empty, RecoverySendCooldownSeconds);
        }

        int cooldownSeconds = GetCooldownSeconds(GetPasswordResetSendCooldownKey(account.Name));
        if (cooldownSeconds > 0)
        {
            return (true, string.Empty, cooldownSeconds);
        }

        string code = GenerateCode();
        DateTime expiresAt = DateTime.UtcNow.AddMinutes(PasswordResetMinutes);

        SetCustomParam(account, PasswordResetHashKey, HashCode("password-reset", account.Name, code));
        SetCustomParam(account, PasswordResetExpiresKey, expiresAt.ToString("o"));
        SetCustomParam(account, PasswordResetAttemptsKey, "0");
        GameServer.Database.SaveObject(account);

        bool sent = await SendEmailAsync(
            account.Mail,
            "Blackthorn password reset",
            BuildRecoveryEmailHtml(
                eyebrow: "Account Recovery",
                title: "Reset your password",
                intro: "We received a request to reset your Blackthorn password. Use the one-time code below in the launcher.",
                codeLabel: "Reset Code",
                code: code,
                expiryMinutes: PasswordResetMinutes,
                closing: "If you did not request this, you can safely ignore this email.",
                accountName: account.Name));

        if (sent)
        {
            StartCooldown(GetPasswordResetSendCooldownKey(account.Name), RecoverySendCooldownSeconds);
            return (true, string.Empty, RecoverySendCooldownSeconds);
        }

        return (false, "Could not send reset email right now.", 0);
    }

    public static (bool Success, string Error) ConfirmPasswordReset(string identifier, string code, string newPassword)
    {
        DbAccount account = FindAccountByIdentifier(identifier);
        if (account == null || RequiresVerifiedEmail(account))
        {
            return (false, "Invalid reset request.");
        }

        if (!ValidatePassword(newPassword, out string passwordError))
        {
            return (false, passwordError);
        }

        int confirmCooldown = GetCooldownSeconds(GetPasswordResetConfirmCooldownKey(account.Name));
        if (confirmCooldown > 0)
        {
            return (false, $"Wait {confirmCooldown}s before trying another code.");
        }

        if (!TryValidateCode(account, PasswordResetHashKey, PasswordResetExpiresKey, PasswordResetAttemptsKey, "password-reset", code, out string codeError))
        {
            StartCooldown(GetPasswordResetConfirmCooldownKey(account.Name), RecoveryConfirmCooldownSeconds);
            return (false, codeError);
        }

        if (!TrySaveResetPassword(account, newPassword))
        {
            return (false, "Could not save your new password. Please try again.");
        }

        RemoveCustomParam(account, PasswordResetHashKey);
        RemoveCustomParam(account, PasswordResetExpiresKey);
        RemoveCustomParam(account, PasswordResetAttemptsKey);
        return (true, string.Empty);
    }

    internal static bool TrySaveResetPassword(DbAccount account, string newPassword)
    {
        account.Password = LoginRequestHandler.CryptPassword(newPassword);
        return GameServer.Database.SaveObject(account);
    }

    private static DbAccount FindAccountByIdentifier(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return null;
        }

        string trimmed = identifier.Trim();
        if (trimmed.Contains("@", StringComparison.Ordinal))
        {
            try
            {
                string normalizedEmail = NormalizeEmail(trimmed);
                return GameServer.Database.SelectObject<DbAccount>(
                    DB.Column(nameof(DbAccount.Mail)).IsEqualTo(normalizedEmail));
            }
            catch
            {
                return null;
            }
        }

        return GameServer.Database.FindObjectByKey<DbAccount>(trimmed.ToLowerInvariant());
    }

    private static bool HasVerifiedEmail(DbAccount account)
    {
        return !string.IsNullOrWhiteSpace(GetCustomParam(account, EmailVerifiedAtKey));
    }

    private static bool TryValidateCode(DbAccount account, string hashKey, string expiresKey, string attemptsKey, string scope, string code, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(code))
        {
            error = "Enter the verification code.";
            return false;
        }

        string storedHash = GetCustomParam(account, hashKey);
        string expiresValue = GetCustomParam(account, expiresKey);
        if (string.IsNullOrWhiteSpace(storedHash) || string.IsNullOrWhiteSpace(expiresValue))
        {
            error = "No active code was found. Request a new one.";
            return false;
        }

        int attempts = GetAttemptCount(account, attemptsKey);
        if (attempts >= MaxCodeAttempts)
        {
            ClearCodeState(account, hashKey, expiresKey, attemptsKey);
            error = "Too many incorrect attempts. Request a new code.";
            return false;
        }

        if (!DateTime.TryParse(expiresValue, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime expiresAt) || expiresAt <= DateTime.UtcNow)
        {
            ClearCodeState(account, hashKey, expiresKey, attemptsKey);
            error = "That code has expired. Request a new one.";
            return false;
        }

        string candidateHash = HashCode(scope, account.Name, code.Trim());
        if (!string.Equals(storedHash, candidateHash, StringComparison.Ordinal))
        {
            attempts++;
            SetCustomParam(account, attemptsKey, attempts.ToString());
            GameServer.Database.SaveObject(account);
            if (attempts >= MaxCodeAttempts)
            {
                ClearCodeState(account, hashKey, expiresKey, attemptsKey);
                error = "Too many incorrect attempts. Request a new code.";
                return false;
            }

            error = $"That code is invalid. {MaxCodeAttempts - attempts} attempts remaining.";
            return false;
        }

        return true;
    }

    private static bool ValidatePassword(string password, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(password))
        {
            error = "Enter a password.";
            return false;
        }

        if (password.Length > 20)
        {
            error = "Your password is too long for the game to handle!";
            return false;
        }

        char[] invalidCharacters = ['@', '~', '%'];
        char invalidCharacter = password.FirstOrDefault(c => invalidCharacters.Contains(c));
        if (invalidCharacter != default)
        {
            error = $"Your password contains an invalid character '{invalidCharacter}'";
            return false;
        }

        return true;
    }

    private static string NormalizeEmail(string email)
    {
        string normalized = new MailAddress(email.Trim()).Address.Trim().ToLowerInvariant();
        if (normalized.Length > 255)
        {
            throw new FormatException("Email is too long.");
        }

        return normalized;
    }

    private static string GenerateCode()
    {
        return RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
    }

    private static string HashCode(string scope, string accountName, string code)
    {
        byte[] input = Encoding.UTF8.GetBytes($"{scope}:{accountName?.ToLowerInvariant()}:{code?.Trim()}");
        byte[] hash = SHA256.HashData(input);
        return Convert.ToHexString(hash);
    }

    private static string MaskEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            return string.Empty;
        }

        string[] parts = email.Split('@');
        string local = parts[0];
        string domain = parts[1];
        if (local.Length <= 2)
        {
            return $"**@{domain}";
        }

        return $"{local[..1]}***{local[^1..]}@{domain}";
    }

    private static string GetCustomParam(DbAccount account, string key)
    {
        return Array.Find(account?.CustomParams ?? Array.Empty<DbAccountXCustomParam>(), p => p.KeyName == key)?.Value ?? string.Empty;
    }

    private static void SetCustomParam(DbAccount account, string key, string value)
    {
        DbAccountXCustomParam existing = Array.Find(account.CustomParams ?? Array.Empty<DbAccountXCustomParam>(), p => p.KeyName == key);
        if (existing != null)
        {
            existing.Value = value;
            GameServer.Database.SaveObject(existing);
            return;
        }

        DbAccountXCustomParam customParam = new(account.Name, key, value);
        GameServer.Database.AddObject(customParam);
        var current = account.CustomParams ?? Array.Empty<DbAccountXCustomParam>();
        var extended = new DbAccountXCustomParam[current.Length + 1];
        current.CopyTo(extended, 0);
        extended[^1] = customParam;
        account.CustomParams = extended;
    }

    private static void RemoveCustomParam(DbAccount account, string key)
    {
        DbAccountXCustomParam existing = Array.Find(account.CustomParams ?? Array.Empty<DbAccountXCustomParam>(), p => p.KeyName == key);
        if (existing == null)
        {
            return;
        }

        GameServer.Database.DeleteObject(existing);
        account.CustomParams = (account.CustomParams ?? Array.Empty<DbAccountXCustomParam>())
            .Where(p => !string.Equals(p.KeyName, key, StringComparison.Ordinal))
            .ToArray();
    }

    private static int GetAttemptCount(DbAccount account, string attemptsKey)
    {
        string value = GetCustomParam(account, attemptsKey);
        return int.TryParse(value, out int attempts) ? Math.Max(0, attempts) : 0;
    }

    private static void ClearCodeState(DbAccount account, string hashKey, string expiresKey, string attemptsKey)
    {
        RemoveCustomParam(account, hashKey);
        RemoveCustomParam(account, expiresKey);
        RemoveCustomParam(account, attemptsKey);
        GameServer.Database.SaveObject(account);
    }

    private static bool IsEmailTakenByAnotherAccount(DbAccount account, string normalizedEmail)
    {
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return false;
        }

        DbAccount existingAccount = GameServer.Database.SelectObject<DbAccount>(
            DB.Column(nameof(DbAccount.Mail)).IsEqualTo(normalizedEmail));

        if (existingAccount == null)
        {
            return false;
        }

        if (string.Equals(existingAccount.Name, account?.Name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return HasVerifiedEmail(existingAccount);
    }

    private static string GetEmailSendCooldownKey(string accountName) => $"recovery_email_send_{accountName?.ToLowerInvariant()}";
    private static string GetEmailConfirmCooldownKey(string accountName) => $"recovery_email_confirm_{accountName?.ToLowerInvariant()}";
    private static string GetPasswordResetSendCooldownKey(string accountName) => $"recovery_password_send_{accountName?.ToLowerInvariant()}";
    private static string GetPasswordResetConfirmCooldownKey(string accountName) => $"recovery_password_confirm_{accountName?.ToLowerInvariant()}";

    private static void StartCooldown(string key, int seconds)
    {
        string expiresAt = DateTime.UtcNow.AddSeconds(seconds).ToString("o");
        BTCache.Set(key, () => expiresAt, seconds);
    }

    private static int GetCooldownSeconds(string key)
    {
        string expiresAtValue = BTCache.Get<string>(key);
        if (string.IsNullOrWhiteSpace(expiresAtValue))
        {
            return 0;
        }

        if (!DateTime.TryParse(expiresAtValue, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime expiresAt))
        {
            BTCache.Remove(key);
            return 0;
        }

        int remainingSeconds = (int)Math.Ceiling((expiresAt - DateTime.UtcNow).TotalSeconds);
        if (remainingSeconds <= 0)
        {
            BTCache.Remove(key);
            return 0;
        }

        return remainingSeconds;
    }

    private static string BuildRecoveryEmailHtml(
        string eyebrow,
        string title,
        string intro,
        string codeLabel,
        string code,
        int expiryMinutes,
        string closing,
        string accountName = null)
    {
        string safeEyebrow = HtmlEncode(eyebrow);
        string safeTitle = HtmlEncode(title);
        string safeIntro = HtmlEncode(intro);
        string safeCodeLabel = HtmlEncode(codeLabel);
        string safeCode = HtmlEncode(code);
        string safeClosing = HtmlEncode(closing);
        string safeExpiry = HtmlEncode($"This code expires in {expiryMinutes} minutes.");
        string accountNameHtml = string.IsNullOrWhiteSpace(accountName)
            ? string.Empty
            : $@"<div style=""margin-top:18px;font-size:15px;line-height:1.8;color:#e6ddd0;""><span style=""color:#bba076;"">Account name:</span> {HtmlEncode(accountName)}</div>";

        return $@"
<!DOCTYPE html>
<html>
  <body style=""margin:0;padding:0;background-color:#0a0910;font-family:Georgia,'Times New Roman',serif;color:#f3ecdf;"">
    <div style=""display:none;max-height:0;overflow:hidden;opacity:0;"">
      Blackthorn {safeTitle}. {safeExpiry}
    </div>
    <table role=""presentation"" cellpadding=""0"" cellspacing=""0"" border=""0"" width=""100%"" style=""width:100%;border-collapse:collapse;background-color:#0a0910;background-image:linear-gradient(180deg,#08070d 0%,#151018 100%);"">
      <tr>
        <td align=""center"" style=""padding:32px 16px;"">
          <table role=""presentation"" cellpadding=""0"" cellspacing=""0"" border=""0"" width=""100%"" style=""max-width:640px;width:100%;border-collapse:collapse;background-color:#120f16;border:1px solid #3a2b18;box-shadow:0 0 0 1px #221a11,0 24px 60px rgba(0,0,0,0.45);"">
            <tr>
              <td style=""padding:18px 24px 0 24px;"">
                <div style=""height:1px;background:linear-gradient(90deg,rgba(0,0,0,0) 0%,#c39d48 50%,rgba(0,0,0,0) 100%);""></div>
              </td>
            </tr>
            <tr>
              <td align=""center"" style=""padding:26px 24px 10px 24px;"">
                <div style=""font-size:12px;letter-spacing:5px;text-transform:uppercase;color:#c7a868;margin-bottom:12px;"">{safeEyebrow}</div>
                <div style=""font-size:56px;line-height:1;font-weight:700;color:#f5efe6;text-shadow:0 2px 12px rgba(0,0,0,0.45);"">Blackthorn</div>
                <div style=""margin-top:10px;font-size:14px;line-height:1.6;color:#bcae92;"">Classic DAoC reimagined.</div>
              </td>
            </tr>
            <tr>
              <td style=""padding:12px 24px 32px 24px;"">
                <table role=""presentation"" cellpadding=""0"" cellspacing=""0"" border=""0"" width=""100%"" style=""width:100%;border-collapse:collapse;background:linear-gradient(180deg,#171219 0%,#100d13 100%);border:1px solid #2e2418;"">
                  <tr>
                    <td style=""padding:32px 28px 28px 28px;text-align:center;"">
                      <div style=""font-size:28px;line-height:1.2;letter-spacing:1px;text-transform:uppercase;color:#f1d29a;"">{safeTitle}</div>
                      <div style=""margin-top:14px;font-size:16px;line-height:1.75;color:#e6ddd0;"">{safeIntro}</div>
                      {accountNameHtml}

                      <div style=""margin-top:28px;padding:12px 18px;border:1px solid #4b3822;background-color:#0f0c11;"">
                        <div style=""font-size:11px;letter-spacing:4px;text-transform:uppercase;color:#bba076;margin-bottom:12px;"">{safeCodeLabel}</div>
                        <div style=""font-size:36px;line-height:1.1;font-weight:700;letter-spacing:8px;color:#f5efe5;"">{safeCode}</div>
                      </div>

                      <div style=""margin-top:18px;font-size:14px;line-height:1.7;color:#d5c6ad;"">{safeExpiry}</div>
                      <div style=""margin-top:18px;font-size:15px;line-height:1.8;color:#e6ddd0;"">{safeClosing}</div>

                      <div style=""margin-top:28px;padding-top:18px;border-top:1px solid #2d2318;font-size:13px;line-height:1.7;color:#9f937c;"">
                        For your security, never share this code with anyone.
                      </div>
                    </td>
                  </tr>
                </table>
              </td>
            </tr>
            <tr>
              <td align=""center"" style=""padding:0 24px 24px 24px;font-size:12px;line-height:1.6;color:#8d8371;"">
                Blackthorn Account Services
              </td>
            </tr>
          </table>
        </td>
      </tr>
    </table>
  </body>
</html>";
    }

    private static string HtmlEncode(string value)
    {
        return System.Net.WebUtility.HtmlEncode(value ?? string.Empty);
    }

    private static async Task<bool> SendEmailAsync(string to, string subject, string html)
    {
        if (string.IsNullOrWhiteSpace(Properties.CLOUDFLARE_EMAIL_ACCOUNT_ID) ||
            string.IsNullOrWhiteSpace(Properties.CLOUDFLARE_EMAIL_API_TOKEN) ||
            string.IsNullOrWhiteSpace(Properties.CLOUDFLARE_EMAIL_FROM_EMAIL))
        {
            Log.Error("Cloudflare Email Sending is not configured. Set cloudflare_email_account_id, cloudflare_email_api_token, and cloudflare_email_from_email server properties.");
            return false;
        }

        try
        {
            string endpoint = string.Format(
                CloudflareEmailSendEndpointFormat,
                Uri.EscapeDataString(Properties.CLOUDFLARE_EMAIL_ACCOUNT_ID.Trim()));

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Properties.CLOUDFLARE_EMAIL_API_TOKEN);
            request.Content = new StringContent(JsonConvert.SerializeObject(new CloudflareEmailRequest
            {
                From = new CloudflareEmailAddress
                {
                    Address = Properties.CLOUDFLARE_EMAIL_FROM_EMAIL,
                    Name = string.IsNullOrWhiteSpace(Properties.CLOUDFLARE_EMAIL_FROM_NAME)
                        ? "Blackthorn"
                        : Properties.CLOUDFLARE_EMAIL_FROM_NAME
                },
                To = new[] { to },
                Subject = subject,
                Html = html,
                Text = ConvertHtmlToPlainText(html)
            }), Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await HttpClient.SendAsync(request);
            string responseText = await response.Content.ReadAsStringAsync();
            CloudflareEmailResponse emailResponse = JsonConvert.DeserializeObject<CloudflareEmailResponse>(responseText);
            if (response.IsSuccessStatusCode && emailResponse?.Success == true)
            {
                return true;
            }

            Log.Error($"Cloudflare email request failed: {(int)response.StatusCode} {response.ReasonPhrase} {responseText}");
            return false;
        }
        catch (Exception ex)
        {
            Log.Error("Failed to send email with Cloudflare Email Sending.", ex);
            return false;
        }
    }

    private static string ConvertHtmlToPlainText(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        string withBreaks = Regex.Replace(html, @"<(br|/p|/div|/tr|/h[1-6])\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        string withoutTags = Regex.Replace(withBreaks, "<[^>]+>", " ");
        string decoded = System.Net.WebUtility.HtmlDecode(withoutTags);
        return Regex.Replace(decoded, @"[ \t\r\f\v]+", " ").Trim();
    }

    private sealed class CloudflareEmailRequest
    {
        [JsonProperty("from")]
        public CloudflareEmailAddress From { get; set; }

        [JsonProperty("to")]
        public string[] To { get; set; }

        [JsonProperty("subject")]
        public string Subject { get; set; }

        [JsonProperty("html")]
        public string Html { get; set; }

        [JsonProperty("text")]
        public string Text { get; set; }
    }

    private sealed class CloudflareEmailAddress
    {
        [JsonProperty("address")]
        public string Address { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }
    }

    private sealed class CloudflareEmailResponse
    {
        [JsonProperty("success")]
        public bool Success { get; set; }
    }
}
