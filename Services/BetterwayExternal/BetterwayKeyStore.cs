using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Reports.Services.UI;

namespace Reports.Services.BetterwayExternal;

/// <summary>The Betterway company accounts that have (or will have) their own external-API keys.</summary>
public enum BetterwayAccount
{
    GotoMobility,
    Autotel,
    Colmobil,
    GotoLease,
}

public enum BetterwayEnvironment
{
    Sandbox,
    Production,
}

public sealed record BetterwayApiKey(string Key, string Secret);

/// <summary>
/// The external-API key and secret of each account, kept in Windows Credential Manager (per Windows user),
/// never in the code, the repo or appsettings. The chosen environment is a user setting.
/// </summary>
public sealed class BetterwayKeyStore(UserSettingsService settings)
{
    private const string EnvironmentSetting = "Betterway.Environment";

    public static string AccountName(BetterwayAccount account) => account switch
    {
        BetterwayAccount.GotoMobility => "מוביליטי",
        BetterwayAccount.Autotel => "אוטותל",
        BetterwayAccount.Colmobil => "כלמוביל",
        BetterwayAccount.GotoLease => "גוטו ליס",
        _ => account.ToString(),
    };

    /// <summary>The Transfer page's list: Betterway's website (drivers) or the external API (customers).</summary>
    public ReportSource TransferSource
    {
        get => Enum.TryParse<ReportSource>(settings.GetSticky("Transfer.Source"), out var s) ? s : ReportSource.Web;
        set => settings.SetSticky("Transfer.Source", value.ToString());
    }

    /// <summary>Skip fines whose customer isn't found, or is ambiguous, in the automatic queue.</summary>
    public bool SkipUnclearCustomers
    {
        get => settings.GetSticky("Transfer.SkipUnclear") == "1";
        set => settings.SetSticky("Transfer.SkipUnclear", value ? "1" : "0");
    }

    public BetterwayEnvironment Environment
    {
        get => Enum.TryParse<BetterwayEnvironment>(settings.GetSticky(EnvironmentSetting), out var e) ? e : BetterwayEnvironment.Sandbox;
        set => settings.SetSticky(EnvironmentSetting, value.ToString());
    }

    public Uri BaseAddress => Environment == BetterwayEnvironment.Production
        ? new Uri("https://api.betterway.co.il/")
        : new Uri("https://sb-appapi.betterway.co.il/");

    /// <summary>Accounts with keys for the current environment.</summary>
    public IReadOnlyList<BetterwayAccount> ConfiguredAccounts() =>
        Enum.GetValues<BetterwayAccount>().Where(a => Get(a) is not null).ToList();

    public BetterwayApiKey? Get(BetterwayAccount account) => Get(account, Environment);

    public BetterwayApiKey? Get(BetterwayAccount account, BetterwayEnvironment environment)
    {
        if (!CredRead(Target(account, environment), CredTypeGeneric, 0, out var ptr)) return null;
        try
        {
            var cred = Marshal.PtrToStructure<Credential>(ptr);
            var key = cred.UserName ?? "";
            var secret = cred.CredentialBlobSize > 0
                ? Encoding.Unicode.GetString(ReadBytes(cred.CredentialBlob, (int)cred.CredentialBlobSize))
                : "";
            return key.Length > 0 && secret.Length > 0 ? new BetterwayApiKey(key, secret) : null;
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public void Save(BetterwayAccount account, BetterwayEnvironment environment, BetterwayApiKey value)
    {
        var blob = Encoding.Unicode.GetBytes(value.Secret);
        var blobPtr = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var cred = new Credential
            {
                Type = CredTypeGeneric,
                TargetName = Target(account, environment),
                UserName = value.Key,
                CredentialBlob = blobPtr,
                CredentialBlobSize = (uint)blob.Length,
                Persist = CredPersistLocalMachine,
                Comment = "FinesDesk – Betterway external API",
            };
            if (!CredWrite(ref cred, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Saving the Betterway key failed");
        }
        finally
        {
            Marshal.FreeHGlobal(blobPtr);
        }
    }

    public void Delete(BetterwayAccount account, BetterwayEnvironment environment) =>
        CredDelete(Target(account, environment), CredTypeGeneric, 0);

    private static string Target(BetterwayAccount account, BetterwayEnvironment environment) =>
        $"FinesDesk/Betterway/{environment}/{account}";

    private static byte[] ReadBytes(IntPtr ptr, int length)
    {
        var bytes = new byte[length];
        Marshal.Copy(ptr, bytes, 0, length);
        return bytes;
    }

    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}
