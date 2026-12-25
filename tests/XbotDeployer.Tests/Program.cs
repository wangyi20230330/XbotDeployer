using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using XbotDeployer.Core;

var total = 0;
var failed = 0;

void Check(string name, bool ok)
{
    total++;
    if (!ok) failed++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
}

string NewTempDir()
{
    var path = Path.Combine(Path.GetTempPath(), $"xbot_test_{Guid.NewGuid():N}");
    Directory.CreateDirectory(path);
    return path;
}

// --- CryptoHelper -----------------------------------------------------------
var flowJson = "{\"name\":\"测试流程\",\"blocks\":[]}";
var encrypted = CryptoHelper.EncryptFlowData(flowJson);
var (cryptoDoc, wasEncrypted) = CryptoHelper.DecryptFlowData(encrypted);
Check("CryptoHelper encrypt/decrypt round-trip", wasEncrypted && cryptoDoc is not null && cryptoDoc.RootElement.GetProperty("name").GetString() == "测试流程");
cryptoDoc?.Dispose();

var (plainDoc, plainWasEncrypted) = CryptoHelper.DecryptFlowData(Encoding.UTF8.GetBytes(flowJson));
Check("CryptoHelper passes through plain JSON", !plainWasEncrypted && plainDoc is not null);
plainDoc?.Dispose();

// --- ContactsDb (Microsoft.Data.Sqlite 11 runtime) -------------------------
var dbDir = NewTempDir();
var dbPath = Path.Combine(dbDir, "contacts.db");
try
{
    var db = new ContactsDb(dbPath);
    Check("ContactsDb starts empty", db.GetAll().Count == 0);
    Check("ContactsDb AddOrUpdate returns true", db.AddOrUpdate("alice", "secret-password", "备注"));
    Check("ContactsDb GetByUsername round-trips", db.GetByUsername("alice") is { Username: "alice", Password: "secret-password", Remark: "备注" });
    Check("ContactsDb GetAll has one row", db.GetAll().Count == 1);
    Check("ContactsDb update overwrites password", db.AddOrUpdate("alice", "new-secret", "r2") && db.GetByUsername("alice")?.Password == "new-secret");
    Check("ContactsDb keeps a single row after upsert", db.GetAll().Count == 1);
    Check("ContactsDb Delete removes the row", db.Delete("alice") && db.GetAll().Count == 0);
    Check("ContactsDb Delete returns false when missing", !db.Delete("alice"));
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    try { Directory.Delete(dbDir, true); } catch { }
}

// --- Packager ---------------------------------------------------------------
var packRoot = NewTempDir();
string? packOutDir = null;
try
{
    var robot = Path.Combine(packRoot, "xbot_robot");
    Directory.CreateDirectory(Path.Combine(robot, ".dev"));
    File.WriteAllText(Path.Combine(robot, "package.json"),
        "{\"name\":\"SmokeApp\",\"version\":\"3\",\"robot_type\":\"app\",\"flows\":[{\"name\":\"主流程\",\"filename\":\"main\",\"kind\":\"Visual\"}]}");
    File.WriteAllText(Path.Combine(robot, ".dev", "main.flow.json"), "{\"name\":\"主流程\",\"blocks\":[]}");
    File.WriteAllText(Path.Combine(robot, "script.py"), "print('hi')\n");

    var newUuid = Guid.NewGuid().ToString();
    var (zipPath, md5, pkgData, jsonPath) = Packager.BuildAppPackage(robot, newAppName: "RenamedApp", newUuid: newUuid);
    packOutDir = Path.GetDirectoryName(zipPath);
    Check("Packager returns a non-empty zip", File.Exists(zipPath) && new FileInfo(zipPath).Length > 0);
    Check("Packager md5 matches zip", md5 == Packager.CalculateMd5(zipPath) && md5.Length == 32);
    Check("Packager sets new name", pkgData["name"]?.ToString() == "RenamedApp");
    Check("Packager sets new uuid", pkgData["uuid"]?.ToString() == newUuid);
    Check("Packager resets version to 1", pkgData["version"]?.ToString() == "1");
    Check("Packager writes JSON sidecar", File.Exists(jsonPath));
    Check("Packager JSON sidecar has no BOM", File.ReadAllBytes(jsonPath)[0] == (byte)'{');

    using (var archive = ZipFile.OpenRead(zipPath))
    {
        Check("Zip has package.json at root", archive.GetEntry("package.json") is not null);
        Check("Zip has flow file", archive.GetEntry(".dev/main.flow.json") is not null);
        Check("Zip has Python source", archive.GetEntry("script.py") is not null);
        Check("Zip uses forward slashes only", archive.Entries.All(e => !e.FullName.Contains('\\')));
    }
}
finally
{
    try { Directory.Delete(packRoot, true); } catch { }
    try { if (!string.IsNullOrEmpty(packOutDir)) Directory.Delete(packOutDir, true); } catch { }
}

// --- ElementMigration: 元素库随 package.bot 迁移（fork v1.1.4 修复移植） ----
var elemRoot = NewTempDir();
var elemOutDirs = new List<string>();
var savedInclude = Environment.GetEnvironmentVariable("XBOT_INCLUDE_ELEMENTS");
var savedStatus = Environment.GetEnvironmentVariable("XBOT_ELEMENT_STATUS");
string JoinCodes(JsonNode? node) => string.Join(",", node!.AsArray().Select(x => x!.GetValue<string>()));
string ReadEntryText(ZipArchiveEntry entry)
{
    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
    return reader.ReadToEnd();
}
try
{
    Environment.SetEnvironmentVariable("XBOT_INCLUDE_ELEMENTS", null);
    Environment.SetEnvironmentVariable("XBOT_ELEMENT_STATUS", null);

    // 标准布局：xbot_robot 同级 xbot_selectors；声明 2 个 + 磁盘 2 个（交集 1）→ 并集 3 个。
    var app = Path.Combine(elemRoot, "app-standard");
    var robot = Path.Combine(app, "xbot_robot");
    Directory.CreateDirectory(Path.Combine(robot, ".dev"));
    var sourcePkgJson = "{\"name\":\"ElemApp\",\"version\":\"3\",\"robot_type\":\"app\",\"selectordependencies\":[\"element_bbb\",\"element_only_manifest\"],\"flows\":[{\"name\":\"主流程\",\"filename\":\"main\",\"kind\":\"Visual\"}]}";
    File.WriteAllText(Path.Combine(robot, "package.json"), sourcePkgJson);
    File.WriteAllText(Path.Combine(robot, ".dev", "main.flow.json"), "{\"name\":\"主流程\",\"blocks\":[]}");
    var selectors = Path.Combine(app, "xbot_selectors");
    Directory.CreateDirectory(Path.Combine(selectors, "element_aaa"));
    Directory.CreateDirectory(Path.Combine(selectors, "element_bbb", "sub"));
    File.WriteAllText(Path.Combine(selectors, "element_aaa", "selectorsV2.xml"), "<selectors/>");
    File.WriteAllText(Path.Combine(selectors, "element_bbb", "sub", "shot.png"), "png");
    File.WriteAllText(Path.Combine(selectors, "requirements.txt"), "requests==2.31.0\n");

    var (elemZip, elemMd5, elemPkg, elemJson) = Packager.BuildAppPackage(robot);
    elemOutDirs.Add(Path.GetDirectoryName(elemZip)!);
    const string unionCodes = "element_aaa,element_bbb,element_only_manifest";
    Check("Elements default includes disk dirs and manifest union", JoinCodes(elemPkg["selectordependencies"]) == unionCodes);
    Check("Elements package.json sidecar is backfilled", JoinCodes(JsonNode.Parse(File.ReadAllText(elemJson))!["selectordependencies"]) == unionCodes);
    Check("Elements sidecar still has no BOM", File.ReadAllBytes(elemJson)[0] == (byte)'{');
    Check("Elements original source package.json untouched", File.ReadAllText(Path.Combine(robot, "package.json")) == sourcePkgJson);
    using (var archive = ZipFile.OpenRead(elemZip))
    {
        Check("Elements zip has element group files", archive.GetEntry("xbot_selectors/element_aaa/selectorsV2.xml") is not null
            && archive.GetEntry("xbot_selectors/element_bbb/sub/shot.png") is not null);
        Check("Elements zip carries selector requirements.txt", archive.GetEntry("xbot_selectors/requirements.txt") is not null);
        Check("Elements zip package.json reflects union", archive.GetEntry("package.json") is { } pkgEntry
            && JoinCodes(JsonNode.Parse(ReadEntryText(pkgEntry))!["selectordependencies"]) == unionCodes);
        Check("Elements zip uses forward slashes only", archive.Entries.All(e => !e.FullName.Contains('\\')));
        Check("Elements zip has no nested xbot_robot prefix", archive.Entries.All(e => !e.FullName.StartsWith("xbot_robot/")));
    }

    var payload = ShadowBotDeployer.BuildCreateDevelopPayload("app-id", "ElemApp", elemPkg, elemMd5);
    var appPayload = payload["appPackage"]!.AsObject();
    Check("Elements payload registers sorted codes", JoinCodes(appPayload["elementLibraryCodes"]) == unionCodes);
    Check("Elements payload default status is 1 in both places",
        appPayload["elementLibraryStatus"]!.GetValue<int>() == 1 && payload["elementLibraryStatus"]!.GetValue<int>() == 1);
    Check("Elements payload keeps upstream core fields", payload["appId"]!.GetValue<string>() == "app-id"
        && appPayload["name"]!.GetValue<string>() == "ElemApp" && appPayload["appType"]!.GetValue<string>() == "app");

    Environment.SetEnvironmentVariable("XBOT_ELEMENT_STATUS", "0");
    var statusZeroPayload = ShadowBotDeployer.BuildCreateDevelopPayload("app-id", "ElemApp", elemPkg, elemMd5);
    Check("Elements XBOT_ELEMENT_STATUS=0 overrides status only",
        JoinCodes(statusZeroPayload["appPackage"]!["elementLibraryCodes"]) == unionCodes
        && statusZeroPayload["appPackage"]!["elementLibraryStatus"]!.GetValue<int>() == 0
        && statusZeroPayload["elementLibraryStatus"]!.GetValue<int>() == 0);
    Environment.SetEnvironmentVariable("XBOT_ELEMENT_STATUS", null);

    // 一键回退：XBOT_INCLUDE_ELEMENTS=0 时不带元素库、不登记，package.json 保持原声明。
    Environment.SetEnvironmentVariable("XBOT_INCLUDE_ELEMENTS", "0");
    var (plainZip, plainMd5, plainPkg, _) = Packager.BuildAppPackage(robot);
    elemOutDirs.Add(Path.GetDirectoryName(plainZip)!);
    using (var plainArchive = ZipFile.OpenRead(plainZip))
    {
        Check("Elements disabled skips xbot_selectors in zip", plainArchive.Entries.All(e => !e.FullName.StartsWith("xbot_selectors/")));
    }
    Check("Elements disabled leaves manifest untouched", JoinCodes(plainPkg["selectordependencies"]) == "element_bbb,element_only_manifest");
    var plainPayload = ShadowBotDeployer.BuildCreateDevelopPayload("app-id", "ElemApp", plainPkg, plainMd5);
    Check("Elements disabled registers empty codes and status 0",
        JoinCodes(plainPayload["appPackage"]!["elementLibraryCodes"]) == ""
        && plainPayload["appPackage"]!["elementLibraryStatus"]!.GetValue<int>() == 0
        && plainPayload["elementLibraryStatus"]!.GetValue<int>() == 0);
    Environment.SetEnvironmentVariable("XBOT_INCLUDE_ELEMENTS", null);

    // 兼容布局 1：仅存在于 xbot_robot/xbot_selectors 的嵌套元素库。
    var nestedApp = Path.Combine(elemRoot, "app-nested");
    var nestedRobot = Path.Combine(nestedApp, "xbot_robot");
    Directory.CreateDirectory(Path.Combine(nestedRobot, "xbot_selectors", "element_nested"));
    File.WriteAllText(Path.Combine(nestedRobot, "package.json"), "{\"name\":\"NestedApp\",\"version\":\"1\",\"robot_type\":\"app\"}");
    File.WriteAllText(Path.Combine(nestedRobot, "xbot_selectors", "element_nested", "selectorsV2.xml"), "<nested/>");
    var (nestedZip, _, nestedPkg, _) = Packager.BuildAppPackage(nestedRobot);
    elemOutDirs.Add(Path.GetDirectoryName(nestedZip)!);
    using (var nestedArchive = ZipFile.OpenRead(nestedZip))
    {
        Check("Elements nested-only layout is discovered", nestedArchive.GetEntry("xbot_selectors/element_nested/selectorsV2.xml") is not null);
        Check("Elements nested-only layout avoids xbot_selectors/xbot_selectors duplication",
            nestedArchive.Entries.All(e => !e.FullName.StartsWith("xbot_selectors/xbot_selectors/")));
    }
    Check("Elements nested-only codes backfilled", JoinCodes(nestedPkg["selectordependencies"]) == "element_nested");

    // 兼容布局 2：robotDir 本身就是应用根目录；不能误取父目录的 xbot_selectors。
    var siblingTrap = Path.Combine(elemRoot, "xbot_selectors", "element_parent_wrong");
    Directory.CreateDirectory(siblingTrap);
    File.WriteAllText(Path.Combine(siblingTrap, "wrong.txt"), "wrong");
    var rootApp = Path.Combine(elemRoot, "app-root-layout");
    Directory.CreateDirectory(Path.Combine(rootApp, "xbot_selectors", "element_rootapp"));
    File.WriteAllText(Path.Combine(rootApp, "package.json"), "{\"name\":\"RootApp\",\"version\":\"1\",\"robot_type\":\"app\"}");
    File.WriteAllText(Path.Combine(rootApp, "xbot_selectors", "element_rootapp", "selectorsV2.xml"), "<root/>");
    var (rootZip, _, rootPkg, _) = Packager.BuildAppPackage(rootApp);
    elemOutDirs.Add(Path.GetDirectoryName(rootZip)!);
    using (var rootArchive = ZipFile.OpenRead(rootZip))
    {
        Check("Elements robotDir-as-app-root layout is discovered", rootArchive.GetEntry("xbot_selectors/element_rootapp/selectorsV2.xml") is not null);
        Check("Elements parent directory is never mistaken for app selectors", rootArchive.Entries.All(e => !e.FullName.Contains("element_parent_wrong")));
    }
    Check("Elements robotDir-as-app-root codes exclude parent trap", JoinCodes(rootPkg["selectordependencies"]) == "element_rootapp");

    // 两种布局同时存在：以 xbot_robot 同级目录为准，嵌套旧副本不得残留。
    var bothApp = Path.Combine(elemRoot, "app-both");
    var bothRobot = Path.Combine(bothApp, "xbot_robot");
    Directory.CreateDirectory(Path.Combine(bothRobot, "xbot_selectors", "element_nested_old"));
    Directory.CreateDirectory(Path.Combine(bothApp, "xbot_selectors", "element_sibling_new"));
    File.WriteAllText(Path.Combine(bothRobot, "package.json"), "{\"name\":\"BothApp\",\"version\":\"1\",\"robot_type\":\"app\"}");
    File.WriteAllText(Path.Combine(bothRobot, "xbot_selectors", "element_nested_old", "selectorsV2.xml"), "<old/>");
    File.WriteAllText(Path.Combine(bothApp, "xbot_selectors", "element_sibling_new", "selectorsV2.xml"), "<new/>");
    var (bothZip, _, bothPkg, _) = Packager.BuildAppPackage(bothRobot);
    elemOutDirs.Add(Path.GetDirectoryName(bothZip)!);
    using (var bothArchive = ZipFile.OpenRead(bothZip))
    {
        Check("Elements sibling layout wins when both exist",
            bothArchive.GetEntry("xbot_selectors/element_sibling_new/selectorsV2.xml") is not null
            && bothArchive.Entries.All(e => !e.FullName.Contains("element_nested_old")));
    }
    Check("Elements sibling-wins codes are exact", JoinCodes(bothPkg["selectordependencies"]) == "element_sibling_new");
}
finally
{
    Environment.SetEnvironmentVariable("XBOT_INCLUDE_ELEMENTS", savedInclude);
    Environment.SetEnvironmentVariable("XBOT_ELEMENT_STATUS", savedStatus);
    try { Directory.Delete(elemRoot, true); } catch { }
    foreach (var dir in elemOutDirs.Distinct())
    {
        try { if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }
}

// --- Scanner.ReadAppPythonVersion ------------------------------------------
var pyRoot = NewTempDir();
try
{
    var robot = Path.Combine(pyRoot, "xbot_robot");
    Directory.CreateDirectory(robot);
    Directory.CreateDirectory(Path.Combine(pyRoot, "venv"));
    File.WriteAllText(Path.Combine(pyRoot, "venv", "pyvenv.cfg"), "home = C:\\Python37\nversion = 3.7.4\n");
    Check("Scanner.ReadAppPythonVersion reads pyvenv.cfg", Scanner.ReadAppPythonVersion(robot) == "3.7.4");
    var noVenvRoot = NewTempDir();
    try { Check("Scanner.ReadAppPythonVersion returns null when absent", Scanner.ReadAppPythonVersion(noVenvRoot) is null); }
    finally { try { Directory.Delete(noVenvRoot, true); } catch { } }
}
finally
{
    try { Directory.Delete(pyRoot, true); } catch { }
}

// --- Scanner.ScanLocalApps --------------------------------------------------
var scanRoot = NewTempDir();
try
{
    var robot = Path.Combine(scanRoot, "apps", "11111111-2222-3333-4444-555555555555", "xbot_robot");
    Directory.CreateDirectory(robot);
    File.WriteAllText(Path.Combine(robot, "package.json"),
        "{\"name\":\"ScanApp\",\"version\":\"7\",\"robot_type\":\"app\",\"flows\":[{},{}]}");
    var apps = Scanner.ScanLocalApps(scanRoot);
    Check("Scanner.ScanLocalApps finds one app", apps.Count == 1);
    Check("Scanner.ScanLocalApps parses metadata", apps.Count == 1 && apps[0].Name == "ScanApp" && apps[0].FlowCount == 2 && apps[0].Version == "7");
}
finally
{
    try { Directory.Delete(scanRoot, true); } catch { }
}

// --- Scanner.GetShadowBotUsers account labels --------------------------------
var usersRoot = NewTempDir();
try
{
    File.WriteAllText(Path.Combine(usersRoot, "Account.xml"),
        """
        <?xml version="1.0" encoding="utf-8"?>
        <ArrayOfAccountInfo xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
          <AccountInfo>
            <Name>13800000001</Name>
            <UserName>user-a@example.com</UserName>
            <Password>cipher-a</Password>
            <UserInfoDisplayName>测试用户A</UserInfoDisplayName>
            <EnterpriseName>示例企业A</EnterpriseName>
          </AccountInfo>
          <AccountInfo>
            <Name>13800000002</Name>
            <UserName>user-b@example.com</UserName>
            <Password>cipher-b</Password>
            <UserInfoDisplayName>测试用户B</UserInfoDisplayName>
            <EnterpriseName>示例企业B</EnterpriseName>
          </AccountInfo>
        </ArrayOfAccountInfo>
        """);

    void CreateUserDb(string userDir, params string[] ownerNames)
    {
        Directory.CreateDirectory(Path.Combine(userDir, "apps"));
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(userDir, "user.db3")}");
        conn.Open();
        using (var create = conn.CreateCommand())
        {
            create.CommandText =
                "CREATE TABLE developmentsync_apps_v2 (uuid TEXT, ownerName TEXT, isRecycleBin INTEGER DEFAULT 0);" +
                "CREATE TABLE development_apps (uuid TEXT, ownerName TEXT);";
            create.ExecuteNonQuery();
        }
        for (var i = 0; i < ownerNames.Length; i++)
        {
            using var insert = conn.CreateCommand();
            insert.CommandText =
                "INSERT INTO developmentsync_apps_v2(uuid, ownerName) VALUES (@uuid, @owner);" +
                "INSERT INTO development_apps(uuid, ownerName) VALUES (@uuid, @owner);";
            insert.Parameters.AddWithValue("@uuid", $"app-{i}");
            insert.Parameters.AddWithValue("@owner", ownerNames[i]);
            insert.ExecuteNonQuery();
        }
    }

    // 第一条 ownerName 不在 Account.xml 中：旧逻辑会回退显示 legacy@example.com，新逻辑应取 user-a 的显示名。
    var profileA = Path.Combine(usersRoot, "982934289361092608");
    CreateUserDb(profileA, "legacy@example.com", "user-a@example.com");
    var profileB = Path.Combine(usersRoot, "897404899203534848");
    CreateUserDb(profileB, "user-b@example.com");

    var users = Scanner.GetShadowBotUsers(usersRoot);
    Check("Scanner.GetShadowBotUsers finds both profiles", users.Count == 2);
    Check("Scanner.GetShadowBotUsers uses Account.xml display name",
        users.FirstOrDefault(u => u.UserDir == profileA)?.DisplayName == "测试用户A (示例企业A)");
    Check("Scanner.GetShadowBotUsers maps second account",
        users.FirstOrDefault(u => u.UserDir == profileB)?.DisplayName == "测试用户B (示例企业B)");
    Check("Scanner.GetShadowBotUsers exposes login name from Account.xml Name",
        users.FirstOrDefault(u => u.UserDir == profileA)?.LoginName == "13800000001"
        && users.FirstOrDefault(u => u.UserDir == profileB)?.LoginName == "13800000002");
    Check("Scanner.GetShadowBotUsers carries local password cipher for receiver autofill",
        users.FirstOrDefault(u => u.UserDir == profileA)?.LocalPasswordCipher == "cipher-a"
        && users.FirstOrDefault(u => u.UserDir == profileB)?.LocalPasswordCipher == "cipher-b");
    Check("Scanner exposes Account.xml UserName alias for dedupe",
        users.FirstOrDefault(u => u.UserDir == profileA)?.AccountUserName == "user-a@example.com"
        && users.FirstOrDefault(u => u.UserDir == profileB)?.AccountUserName == "user-b@example.com");

    var receiverOptions = ReceiverAccountDirectory.BuildFromUsers(users);
    Check("ReceiverAccountDirectory builds options for every local user", receiverOptions.Count == users.Count);
    Check("ReceiverAccountDirectory falls back to manual password when cipher cannot be decoded",
        receiverOptions.Any(o => o.LoginName == "13800000001" && !o.HasPassword && o.IsLocalUser));
    Check("Local user option shows only the login name on one line",
        receiverOptions.All(o => o.IsLocalUser && o.DisplayText == o.LoginName && !o.DisplayText.Contains('\n')));
    Check("ReceiverAccountDirectory never puts a password into display text",
        receiverOptions.All(o => !o.DisplayText.Contains("cipher-a") && !o.DisplayText.Contains("cipher-b")));

    var savedContact = new ContactItem(1, "saved@example.com", "saved-password", "备注", "", null);
    var mergedChoices = ReceiverAccountDirectory.MergeChoices(new[] { savedContact }, receiverOptions);
    Check("Merged choices put saved contacts before local users",
        mergedChoices.Count == receiverOptions.Count + 1
        && !mergedChoices[0].IsLocalUser && mergedChoices[0].DisplayText == "saved@example.com"
        && mergedChoices[0].Password == "saved-password"
        && mergedChoices.Skip(1).All(o => o.IsLocalUser));
    Check("Merged choices keep local users as plain login names",
        mergedChoices.Skip(1).All(o => o.DisplayText == o.LoginName && o.DisplayText == o.LoginName.Trim()));

    // 同一账号既在常用联系人又在本地用户：按 LoginName 或 Account.xml UserName 去重，只保留上面联系人一条。
    var dedupeByLogin = ReceiverAccountDirectory.MergeChoices(
        new[] { new ContactItem(2, "13800000001", "saved-pwd-1", "", "2026-12-24 10:00:00", "2026-12-25 10:00:00") },
        receiverOptions);
    Check("Merged choices dedupe contact and local user by LoginName",
        dedupeByLogin.Count == receiverOptions.Count
        && dedupeByLogin.Count(o => string.Equals(o.LoginName, "13800000001", StringComparison.OrdinalIgnoreCase)) == 1
        && !dedupeByLogin[0].IsLocalUser && dedupeByLogin[0].Password == "saved-pwd-1"
        && dedupeByLogin.Skip(1).All(o => o.IsLocalUser && o.LoginName == "13800000002"));

    var dedupeByAlias = ReceiverAccountDirectory.MergeChoices(
        new[] { new ContactItem(3, "user-a@example.com", "saved-pwd-alias", "", "2026-12-24 10:00:00", null) },
        receiverOptions);
    Check("Merged choices dedupe contact and local user by Account.xml UserName alias",
        dedupeByAlias.Count == receiverOptions.Count
        && dedupeByAlias.Count(o => string.Equals(o.AccountUserName, "user-a@example.com", StringComparison.OrdinalIgnoreCase)) == 1
        && dedupeByAlias.Count(o => o.LoginName == "13800000001") == 0
        && !dedupeByAlias[0].IsLocalUser);

    // 常用联系人按最近使用时间倒序（没有 last_used_at 才回退 created_at），不按保存顺序。
    var usageOrdered = ReceiverAccountDirectory.MergeChoices(new[]
    {
        new ContactItem(10, "older@example.com", "p1", "", "2026-12-20 10:00:00", "2026-12-24 09:00:00"),
        new ContactItem(11, "recent@example.com", "p2", "", "2026-12-19 10:00:00", "2026-12-25 09:00:00"),
        new ContactItem(12, "never-used-new@example.com", "p3", "", "2026-12-25 08:00:00", null)
    }, Array.Empty<ReceiverAccountOption>());
    Check("Merged choices sort saved contacts by last used time then created time",
        usageOrdered.Select(o => o.DisplayText).SequenceEqual(new[]
        {
            "recent@example.com", "never-used-new@example.com", "older@example.com"
        }));

    var sameAliasLocal = new ReceiverAccountOption
    {
        DisplayText = "solo", LoginName = "solo", AccountUserName = "solo",
        Password = "local-password", IsLocalUser = true
    };
    var unmatchedLocal = ReceiverAccountDirectory.MergeChoices(Array.Empty<ContactItem>(), new[] { sameAliasLocal });
    Check("Unmatched local user whose alias equals login name is not dropped",
        unmatchedLocal.Count == 1 && unmatchedLocal[0].IsLocalUser && unmatchedLocal[0].DisplayText == "solo");
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    try { Directory.Delete(usersRoot, true); } catch { }
}

var fallbackUsersRoot = NewTempDir();
try
{
    File.WriteAllText(Path.Combine(fallbackUsersRoot, "Account.xml"),
        """
        <?xml version="1.0" encoding="utf-8"?>
        <ArrayOfAccountInfo xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
          <AccountInfo>
            <Name>solo@example.com</Name>
            <UserName>solo@example.com</UserName>
            <UserInfoDisplayName>Solo</UserInfoDisplayName>
            <EnterpriseName>Solo Inc</EnterpriseName>
          </AccountInfo>
        </ArrayOfAccountInfo>
        """);
    var soloProfile = Path.Combine(fallbackUsersRoot, "333333333333333333");
    Directory.CreateDirectory(Path.Combine(soloProfile, "apps"));
    var fallbackUsers = Scanner.GetShadowBotUsers(fallbackUsersRoot);
    Check("Scanner.GetShadowBotUsers falls back to Account.xml order",
        fallbackUsers.Count == 1 && fallbackUsers[0].DisplayName == "Solo (Solo Inc)");
}
finally
{
    try { Directory.Delete(fallbackUsersRoot, true); } catch { }
}

var logMapUsersRoot = NewTempDir();
var logMapLogDir = NewTempDir();
try
{
    File.WriteAllText(Path.Combine(logMapUsersRoot, "Account.xml"),
        """
        <?xml version="1.0" encoding="utf-8"?>
        <ArrayOfAccountInfo xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
          <AccountInfo>
            <Name>first@example.com</Name>
            <UserName>first@example.com</UserName>
            <UserInfoDisplayName>First</UserInfoDisplayName>
            <EnterpriseName>First Inc</EnterpriseName>
          </AccountInfo>
          <AccountInfo>
            <Name>second@example.com</Name>
            <UserName>second@example.com</UserName>
            <UserInfoDisplayName>Second</UserInfoDisplayName>
            <EnterpriseName>Second Inc</EnterpriseName>
          </AccountInfo>
        </ArrayOfAccountInfo>
        """);

    var logProfile = Path.Combine(logMapUsersRoot, "444444444444444444");
    Directory.CreateDirectory(Path.Combine(logProfile, "apps"));
    File.WriteAllText(Path.Combine(logMapLogDir, "20261223.log"),
        "2026-12-23 10:00:00,000 [1] [INFO] : login success. username: second@example.com, platform: , auto_login: True\n" +
        @"2026-12-23 10:00:01,000 [2] [INFO] : open C:\ShadowBot\users\444444444444444444\apps\demo\xbot_robot\package.json" + "\n");

    var logMappedUsers = Scanner.GetShadowBotUsers(logMapUsersRoot, logMapLogDir);
    Check("Scanner.GetShadowBotUsers maps profile by login history",
        logMappedUsers.Count == 1 && logMappedUsers[0].DisplayName == "Second (Second Inc)");
}
finally
{
    try { Directory.Delete(logMapUsersRoot, true); } catch { }
    try { Directory.Delete(logMapLogDir, true); } catch { }
}

Console.WriteLine(failed == 0 ? $"ALL {total} CHECKS PASSED" : $"{failed}/{total} CHECKS FAILED");
return failed == 0 ? 0 : 1;
