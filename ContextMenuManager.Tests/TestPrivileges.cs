using System;
using System.Reflection;

namespace ContextMenuManager.Tests
{
    internal static class TestPrivileges
    {
        /// <summary>在启用还原特权的情况下执行，用于构造TrustedInstaller所有的测试项</summary>
        public static void WithRestore(Action action)
        {
            var type = typeof(Methods.PrivilegedRegistry).GetNestedType("PrivilegeScope", BindingFlags.NonPublic)!;
            using var scope = (IDisposable)Activator.CreateInstance(type, [new[] { "SeBackupPrivilege", "SeRestorePrivilege", "SeTakeOwnershipPrivilege" }])!;
            action();
        }
    }
}
