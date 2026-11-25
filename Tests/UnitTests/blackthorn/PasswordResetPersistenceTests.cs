using System.Data.SQLite;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DOL.Database;
using DOL.Database.Handlers;
using DOL.GS;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;

namespace Blackthorn.UnitTests;

[CollectionDefinition("Password reset persistence", DisableParallelization = true)]
public sealed class PasswordResetPersistenceCollection;

[Collection("Password reset persistence")]
public sealed class PasswordResetPersistenceTests : IDisposable
{
    private const string AccountName = "resettest";
    private const string Email = "reset@example.test";
    private const string Code = "123456";
    private const string OldPassword = "BeforeReset123";
    private const string NewPassword = "AfterReset@~%123!";
    private const string TestApiKey = "test-reset-key";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"password-reset-{Guid.NewGuid():N}.sqlite");
    private readonly GameServer? _previousServer = GameServer.Instance;
    private readonly bool _requireVerifiedEmail = Properties.REQUIRE_VERIFIED_RECOVERY_EMAIL;
    private readonly string _apiKey = Properties.BTAPI_KEY;
    private readonly SqliteObjectDatabase _database;

    public PasswordResetPersistenceTests()
    {
        _database = new SqliteObjectDatabase($"Data Source={_path};Pooling=False");
        _database.RegisterDataObject(typeof(DbAccount));
        _database.RegisterDataObject(typeof(DbAccountXCustomParam));
        _database.RegisterDataObject(typeof(DbCoreCharacter));
        _database.RegisterDataObject(typeof(DbBans));
        _database.RegisterDataObject(typeof(DbAchievement));
        _database.RegisterDataObject(typeof(DbBadgeXAccount));
        _database.RegisterDataObject(typeof(DbFriend));
        _database.RegisterDataObject(typeof(DbFriendRequest));
        _database.RegisterDataObject(typeof(DbFriendActivity));
        Assert.True(_database.AddObject(new DbAccount
        {
            Name = AccountName,
            Mail = Email,
            Password = LoginRequestHandler.CryptPassword(OldPassword)
        }));

        var server = (GameServer)RuntimeHelpers.GetUninitializedObject(typeof(GameServer));
        typeof(GameServer).GetField("m_database", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(server, _database);
        GameServer.LoadTestDouble(server);
        Properties.REQUIRE_VERIFIED_RECOVERY_EMAIL = true;
        Properties.BTAPI_KEY = TestApiKey;
    }

    [Fact]
    public void EmailResetCanRetryWithTheSameCodeAfterAFailedPasswordWrite()
    {
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"password-reset:{AccountName}:{Code}")));
        AddAccountParam("bt_email_verified_utc", DateTime.UtcNow.ToString("o"));
        AddAccountParam("bt_password_reset_code_hash", hash);
        AddAccountParam("bt_password_reset_expires_utc", DateTime.UtcNow.AddMinutes(15).ToString("o"));
        AddAccountParam("bt_password_reset_attempts", "1");
        RejectPasswordWrites();

        var failedReset = AccountRecoveryService.ConfirmPasswordReset(Email, Code, NewPassword);

        Assert.False(failedReset.Success);
        Assert.Contains("try again", failedReset.Error);
        Assert.Equal(LoginRequestHandler.CryptPassword(OldPassword), ReadAccount().Password);
        Assert.Contains(ReadAccount().CustomParams, param => param.KeyName == "bt_password_reset_attempts" && param.Value == "1");

        ExecuteSql("DROP TRIGGER reject_password_update");
        Assert.True(AccountRecoveryService.ConfirmPasswordReset(Email, Code, NewPassword).Success);
        Assert.Equal(LoginRequestHandler.CryptPassword(NewPassword), ReadAccount().Password);
        Assert.DoesNotContain(ReadAccount().CustomParams, param => param.KeyName.StartsWith("bt_password_reset_", StringComparison.Ordinal));
        Assert.False(AccountRecoveryService.ConfirmPasswordReset(Email, Code, OldPassword).Success);
    }

    [Fact]
    public async Task InternalResetReturnsFailureWhenThePasswordWriteFails()
    {
        RejectPasswordWrites();
        var context = new DefaultHttpContext();
        context.Request.Headers["BTAPI_KEY"] = TestApiKey;
        using var requestBody = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new { username = AccountName, password = NewPassword }));
        using var responseBody = new MemoryStream();
        context.Request.Body = requestBody;
        context.Response.Body = responseBody;

        await new ResetPasswordRouteHandler().HandleRequest(context, new TaskCompletionSource());

        responseBody.Position = 0;
        using var result = await JsonDocument.ParseAsync(responseBody);
        Assert.False(result.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("Failed to reset password", result.RootElement.GetProperty("error").GetString());
        Assert.Equal(LoginRequestHandler.CryptPassword(OldPassword), ReadAccount().Password);
    }

    private DbAccount ReadAccount() => _database.FindObjectByKey<DbAccount>(AccountName);

    private void AddAccountParam(string key, string value) =>
        Assert.True(_database.AddObject(new DbAccountXCustomParam(AccountName, key, value)));

    private void RejectPasswordWrites() =>
        ExecuteSql("CREATE TRIGGER reject_password_update BEFORE UPDATE OF Password ON Account BEGIN SELECT RAISE(IGNORE); END");

    private void ExecuteSql(string sql)
    {
        using var connection = new SQLiteConnection($"Data Source={_path};Pooling=False");
        connection.Open();
        using var command = new SQLiteCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        Properties.BTAPI_KEY = _apiKey;
        Properties.REQUIRE_VERIFIED_RECOVERY_EMAIL = _requireVerifiedEmail;
        GameServer.LoadTestDouble(_previousServer!);
        File.Delete(_path);
    }
}
