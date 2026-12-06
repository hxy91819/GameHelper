using System.IO;
using System.Text.Json;
using GameHelper.Desktop;

namespace GameHelper.Tests;

public sealed class PrivateCollectionPasswordTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gh-private-" + Guid.NewGuid().ToString("N"));
    private string Config => Path.Combine(_root, "config.yml");
    private string CredentialPath => Path.GetFullPath(Config) + ".private-collection.json";

    public PrivateCollectionPasswordTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task MissingFileMeansNoPasswordAndReadOnlyCannotWrite()
    {
        var store = new PrivateCollectionPasswordStore(Config);
        Assert.False(store.HasPassword);
        Assert.True(store.CanPersist);
        var readOnly = new PrivateCollectionPasswordStore(Config, readOnly: true);
        Assert.False(readOnly.CanPersist);
        await Assert.ThrowsAsync<InvalidOperationException>(() => readOnly.SetAsync("abcd"));
        var noPath = new PrivateCollectionPasswordStore(null);
        Assert.False(noPath.CanPersist);
        await Assert.ThrowsAsync<InvalidOperationException>(() => noPath.SetAsync("abcd"));
    }

    [Fact]
    public async Task SetupStoresOnlyASaltedHashInTheExistingFormatAndVerificationIsCaseInsensitive()
    {
        var store = new PrivateCollectionPasswordStore(Config);
        await store.SetAsync("AbC123");
        Assert.True(store.HasPassword);
        var json = File.ReadAllText(CredentialPath);
        Assert.DoesNotContain("AbC123", json, StringComparison.OrdinalIgnoreCase);
        using var credential = JsonDocument.Parse(json);
        Assert.Equal(1, credential.RootElement.GetProperty("Version").GetInt32());
        Assert.Equal(210_000, credential.RootElement.GetProperty("Iterations").GetInt32());
        Assert.Equal(16, credential.RootElement.GetProperty("Salt").GetBytesFromBase64().Length);
        Assert.Equal(32, credential.RootElement.GetProperty("Hash").GetBytesFromBase64().Length);

        var reopened = new PrivateCollectionPasswordStore(Config);
        Assert.True(reopened.HasPassword);
        Assert.True(await reopened.VerifyAsync("abc123"));
        Assert.True(await reopened.VerifyAsync("ABC123"));
        Assert.False(await reopened.VerifyAsync("abc124"));
        Assert.False(await reopened.VerifyAsync(""));

        var access = new PrivateCollectionAccess(reopened);
        Assert.False(access.IsUnlocked);
        var generation = access.UnlockGeneration;
        Assert.False(await reopened.VerifyAsync("wrong"));
        Assert.False(access.IsUnlocked);
        Assert.True(await reopened.VerifyAsync("abc123"));
        Assert.True(access.TryCompleteUnlock(generation));
        Assert.True(access.IsUnlocked);
        access.Lock();
        Assert.False(access.IsUnlocked);
        Assert.False(access.TryCompleteUnlock(generation));
    }

    [Theory]
    [InlineData("abcd", true)]
    [InlineData("A1b2C3d4", true)]
    [InlineData("abc", false)]
    [InlineData("123456789012345678901234567890123", false)]
    [InlineData("abc 12", false)]
    [InlineData("密码1234", false)]
    [InlineData("abc-12", false)]
    public void PasswordAlphabetAndLengthAreEnforced(string password, bool valid) =>
        Assert.Equal(valid, PrivateCollectionPasswordStore.Validate(password) is null);

    [Fact]
    public async Task ChangeAndRemoveRequireTheCurrentPassword()
    {
        var store = new PrivateCollectionPasswordStore(Config);
        await store.SetAsync("oldpass");
        await Assert.ThrowsAsync<ArgumentException>(() => store.ChangeAsync("wrong", "newpass"));
        Assert.True(await store.VerifyAsync("oldpass"));
        await store.ChangeAsync("OLDPASS", "newpass");
        Assert.False(await store.VerifyAsync("oldpass"));
        Assert.True(await store.VerifyAsync("NEWPASS"));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ClearAsync("wrong"));
        Assert.True(store.HasPassword);
        await store.ClearAsync("newpass");
        Assert.False(store.HasPassword);
        Assert.False(File.Exists(CredentialPath));
    }

    [Fact]
    public async Task FormExplainsValidationAndWrongPassword()
    {
        var store = new PrivateCollectionPasswordStore(Config);
        var form = new PrivateCollectionPasswordForm(store);
        Assert.False(await form.SetupAsync("abc", "abc"));
        Assert.Contains("4–32", form.Error);
        Assert.False(await form.SetupAsync("abcd", "abce"));
        Assert.Contains("不一致", form.Error);
        Assert.True(await form.SetupAsync("abcd", "ABCD"));

        Assert.False(await form.UnlockAsync(""));
        Assert.Contains("请输入密码", form.Error);
        Assert.False(await form.UnlockAsync("wrong"));
        Assert.Contains("不正确", form.Error);
        Assert.True(await form.UnlockAsync("AbCd"));

        Assert.False(await form.ChangeAsync("bad", "next1", "next1"));
        Assert.Contains("当前密码", form.Error);
        Assert.True(await form.ChangeAsync("abcd", "next1", "NEXT1"));
        Assert.True(await form.RemoveAsync("next1"));
        Assert.False(store.HasPassword);
    }

    [Fact]
    public void CorruptOrMalformedCredentialIsTreatedAsUnset()
    {
        File.WriteAllText(CredentialPath, "{broken");
        Assert.False(new PrivateCollectionPasswordStore(Config).HasPassword);
        File.WriteAllText(CredentialPath, """{"Version":1,"Salt":"xx","Hash":"yy","Iterations":210000}""");
        Assert.False(new PrivateCollectionPasswordStore(Config).HasPassword);
        File.WriteAllText(CredentialPath, """{"Version":99,"Salt":"AAAAAAAAAAAAAAAAAAAAAA==","Hash":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=","Iterations":210000}""");
        Assert.False(new PrivateCollectionPasswordStore(Config).HasPassword);
    }

    [Fact]
    public void ConsolePasswordKeyboardRejectsSpacesAndStopsAtThePasswordLimit()
    {
        var keyboard = new ConsoleKeyboard("", PrivateCollectionPasswordStore.MaximumLength, alphanumericOnly: true);
        keyboard.Move(6, 3); // 空格
        keyboard.Press();
        Assert.Equal("", keyboard.Text);
        keyboard.Move(-6, -3); // A
        keyboard.Press();
        Assert.Equal("A", keyboard.Text);
        var limited = new ConsoleKeyboard("", 2, alphanumericOnly: true);
        limited.Press(); limited.Move(1, 0); limited.Press(); limited.Move(1, 0); limited.Press();
        Assert.Equal("AB", limited.Text);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (IOException) { }
    }
}
