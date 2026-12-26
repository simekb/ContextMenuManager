using ContextMenuManager.Methods;
using Microsoft.Win32;
using System;
using System.Security;
using System.Security.AccessControl;
using Xunit;

namespace ContextMenuManager.Tests
{
    /// <summary>对模拟的TrustedInstaller保护项进行读写，需要管理员权限</summary>
    public sealed class ProtectedRegistryTests : IDisposable
    {
        private const AccessControlSections Sections = AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access;
        // 与系统菜单项相同的权限：TrustedInstaller所有且完全控制，管理员、SYSTEM和用户只读，不继承父项
        private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
        private const string ProtectedSddl = $"O:{TrustedInstaller}G:{TrustedInstaller}D:PAI(A;CI;KA;;;{TrustedInstaller})(A;CI;KR;;;SY)(A;CI;KR;;;BA)(A;CI;KR;;;BU)";

        private readonly string name = $"CMM_Test_{Guid.NewGuid():N}";
        private string SubPath => $@"SOFTWARE\Classes\{name}";
        private string ClassesPath => $@"HKEY_CLASSES_ROOT\{name}";
        private string ItemPath => $@"{ClassesPath}\shell\item";

        public ProtectedRegistryTests()
        {
            using (var key = Registry.LocalMachine.CreateSubKey($@"{SubPath}\shell\item\command"))
            {
                key.SetValue("", @"%SystemRoot%\notepad.exe", RegistryValueKind.ExpandString);
            }
            using (var key = Registry.LocalMachine.OpenSubKey($@"{SubPath}\shell\item", true)) key!.SetValue("Extended", "");
            foreach (var path in new[] { @"\shell\item\command", @"\shell\item", @"\shell", "" }) Protect(SubPath + path);
        }

        public void Dispose()
        {
            PrivilegedRegistry.DeleteTree($@"HKEY_LOCAL_MACHINE\{SubPath}");
            PrivilegedRegistry.DeleteTree($@"HKEY_CURRENT_USER\{SubPath}");
        }

        private static bool KeyExists(string regPath)
        {
            using var key = Registry.ClassesRoot.OpenSubKey(regPath[(regPath.IndexOf('\\') + 1)..]);
            return key != null;
        }

        private static void Protect(string subPath)
        {
            // 以备份/还原语义打开的句柄才能把所有者设为TrustedInstaller
            var security = new RegistrySecurity();
            security.SetSecurityDescriptorSddlForm(ProtectedSddl, Sections);
            TestPrivileges.WithRestore(() =>
            {
                using var key = Registry.LocalMachine.OpenSubKey(subPath, RegistryKeyPermissionCheck.ReadWriteSubTree,
                    RegistryRights.ChangePermissions | RegistryRights.TakeOwnership | RegistryRights.ReadPermissions);
                key!.SetAccessControl(security);
            });
        }

        private static string Sddl(string subPath)
        {
            using var key = Registry.LocalMachine.OpenSubKey(subPath, RegistryKeyPermissionCheck.ReadSubTree, RegistryRights.ReadPermissions);
            return key!.GetAccessControl(Sections).GetSecurityDescriptorSddlForm(Sections);
        }

        private string[] AllSddl() => [Sddl(SubPath), Sddl($@"{SubPath}\shell"), Sddl($@"{SubPath}\shell\item"), Sddl($@"{SubPath}\shell\item\command")];

        [Fact]
        public void SetupReallyDeniesOrdinaryWrites()
        {
            Assert.Contains(TrustedInstaller, Sddl(SubPath));
            var error = Record.Exception(() => Registry.SetValue(ItemPath, "x", ""));
            Assert.True(error is UnauthorizedAccessException or SecurityException, error?.ToString() ?? "write unexpectedly succeeded");
        }

        [Fact]
        public void ValueWritesSucceedAndKeepSecurityDescriptors()
        {
            var before = AllSddl();
            RegistryEx.SetValue(ItemPath, "HideBasedOnVelocityId", 0x639bc8);
            Assert.Equal(0x639bc8, Registry.GetValue(ItemPath, "HideBasedOnVelocityId", null));
            RegistryEx.DeleteValue(ItemPath, "Extended");
            Assert.Null(Registry.GetValue(ItemPath, "Extended", null));
            Assert.Equal(before, AllSddl());
        }

        [Fact]
        public void CreatesNestedKeysUnderProtectedParent()
        {
            var before = AllSddl();
            RegistryEx.SetValue($@"{ClassesPath}\shell\new\command", "", "cmd");
            Assert.Equal("cmd", Registry.GetValue($@"{ClassesPath}\shell\new\command", "", null));
            RegistryEx.DeleteKeyTree($@"{ClassesPath}\shell\new", true);
            Assert.False(KeyExists($@"{ClassesPath}\shell\new"));
            Assert.Equal(before, AllSddl());
        }

        [Fact]
        public void MovingBackAndForthKeepsUnexpandedValues()
        {
            var backup = $@"{ClassesPath}\-shell\item";
            RegistryEx.MoveTo(ItemPath, backup);
            Assert.False(KeyExists(ItemPath));
            RegistryEx.MoveTo(backup, ItemPath);
            Assert.False(KeyExists(backup));
            using var key = RegistryEx.GetRegistryKey($@"{ItemPath}\command");
            Assert.Equal(RegistryValueKind.ExpandString, key!.GetValueKind(""));
            Assert.Equal(@"%SystemRoot%\notepad.exe", key.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        }

        [Fact]
        public void DeletesProtectedTree()
        {
            RegistryEx.DeleteKeyTree(ItemPath, true);
            Assert.False(KeyExists(ItemPath));
            Assert.True(KeyExists($@"{ClassesPath}\shell"));
        }

        [Fact]
        public void MissingKeysAreNotCreatedByReads()
        {
            Assert.Null(RegistryEx.GetRegistryKey($@"{ClassesPath}\missing", true));
            Assert.Null(PrivilegedRegistry.Open($@"{ClassesPath}\missing", false));
            Assert.False(KeyExists($@"{ClassesPath}\missing"));
        }

        [Fact]
        public void EmptyKeyNameNeverDeletesParent()
        {
            Assert.Throws<ArgumentException>(() => RegistryEx.DeleteKeyTree($@"{ClassesPath}\shell\", true));
            Assert.Throws<ArgumentException>(() => PrivilegedRegistry.DeleteTree(@"HKEY_CLASSES_ROOT\"));
            Assert.True(KeyExists(ItemPath));
        }
    }
}
