using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;

#nullable enable

namespace ContextMenuManager.Methods
{
    /// <summary>以备份/还原语义访问受保护（如TrustedInstaller所有）的注册表项</summary>
    /// <remarks>
    /// 该方式由SeBackupPrivilege和SeRestorePrivilege特权授权，不经过注册表项的ACL检查，
    /// 因此无需更改所有者或访问规则。切勿改回“获取所有权”的做法：那会永久改写系统注册表项的权限，
    /// 导致系统组件和其他软件更新失败（例如 wsl --update 报 1603）。
    /// </remarks>
    internal static class PrivilegedRegistry
    {
        private const string ClassesPath = @"SOFTWARE\Classes";
        private static readonly object PrivilegeLock = new();

        /// <summary>打开（或创建）注册表项，不改变其安全描述符</summary>
        /// <returns>项不存在且不要求创建时返回null。返回的RegistryKey的Name属性为空</returns>
        public static RegistryKey? Open(string regPath, bool create)
        {
            RegistryEx.GetRootAndSubRegPath(regPath, out var root, out var subPath);
            Resolve(ref root, ref subPath);
            if (!create && !Exists(root, subPath)) return null;
            return RegistryKey.FromHandle(OpenHandle(root, subPath));
        }

        /// <summary>递归删除注册表项</summary>
        public static void DeleteTree(string regPath)
        {
            RegistryEx.GetRootAndSubRegPath(regPath, out var root, out var subPath);
            if (root.Name == Registry.ClassesRoot.Name)
            {
                // HKCR是HKCU与HKLM的合并视图，两处都要删除
                var classesPath = $@"{ClassesPath}\{RequireSubPath(subPath)}";
                DeleteTree(Registry.CurrentUser, classesPath);
                DeleteTree(Registry.LocalMachine, classesPath);
            }
            else DeleteTree(root, RequireSubPath(subPath));
        }

        private static void DeleteTree(RegistryKey root, string subPath)
        {
            if (!Exists(root, subPath)) return;
            using var handle = OpenHandle(root, subPath);
            using (var key = RegistryKey.FromHandle(new SafeRegistryHandle(handle.DangerousGetHandle(), false)))
            {
                foreach (var name in key.GetSubKeyNames()) DeleteTree(root, $@"{subPath}\{name}");
            }
            // RegDeleteKeyEx会重新检查ACL，而NtDeleteKey使用已授权的句柄
            var status = NtDeleteKey(handle);
            if (status != 0) throw new Win32Exception(RtlNtStatusToDosError(status));
        }

        private static string RequireSubPath(string subPath)
        {
            return string.IsNullOrWhiteSpace(subPath) || subPath.EndsWith('\\')
                ? throw new ArgumentException("Refusing to delete a registry root.", nameof(subPath)) : subPath;
        }

        /// <summary>将HKCR合并视图路径解析为实际所在的位置，HKCU优先</summary>
        private static void Resolve(ref RegistryKey root, ref string subPath)
        {
            if (root.Name != Registry.ClassesRoot.Name) return;
            subPath = $@"{ClassesPath}\{subPath}";
            root = Exists(Registry.CurrentUser, subPath) ? Registry.CurrentUser : Registry.LocalMachine;
        }

        private static bool Exists(RegistryKey root, string subPath)
        {
            try
            {
                using var key = root.OpenSubKey(subPath);
                return key != null;
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
            {
                return true; // 拒绝访问说明项存在
            }
        }

        private static SafeRegistryHandle OpenHandle(RegistryKey root, string subPath)
        {
            lock (PrivilegeLock)
            {
                using var privileges = new PrivilegeScope("SeBackupPrivilege", "SeRestorePrivilege");
                var error = RegCreateKeyEx(root.Handle, subPath, 0, null, REG_OPTION_BACKUP_RESTORE,
                    KEY_READ | KEY_WRITE | DELETE, IntPtr.Zero, out var handle, out _);
                if (error == 0) return handle;
                handle.Dispose();
                if (error == ERROR_ACCESS_DENIED) throw new UnauthorizedAccessException($@"{root.Name}\{subPath}");
                throw new Win32Exception(error);
            }
        }

        /// <summary>临时启用特权，释放时恢复原状态</summary>
        private sealed class PrivilegeScope : IDisposable
        {
            private readonly SafeAccessTokenHandle token;
            private readonly TOKEN_PRIVILEGES[] previous;

            public PrivilegeScope(params string[] names)
            {
                previous = new TOKEN_PRIVILEGES[names.Length];
                if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token))
                    throw new Win32Exception();
                try
                {
                    for (var i = 0; i < names.Length; i++)
                    {
                        var state = new TOKEN_PRIVILEGES { Count = 1, Attributes = SE_PRIVILEGE_ENABLED };
                        if (!LookupPrivilegeValue(null, names[i], out state.Luid)) throw new Win32Exception();
                        if (!AdjustTokenPrivileges(token, false, ref state, Marshal.SizeOf<TOKEN_PRIVILEGES>(),
                            out previous[i], out _)) throw new Win32Exception();
                        // 未持有特权时函数仍返回成功，需检查错误码
                        if (Marshal.GetLastPInvokeError() == ERROR_NOT_ALL_ASSIGNED)
                            throw new UnauthorizedAccessException($"Privilege not held: {names[i]}");
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                foreach (var item in previous)
                {
                    if (item.Count == 0) continue; // 原本就已启用
                    var state = item;
                    AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero);
                }
                token.Dispose();
            }
        }

        private const uint REG_OPTION_BACKUP_RESTORE = 0x4;
        private const int KEY_READ = 0x20019;
        private const int KEY_WRITE = 0x20006;
        private const int DELETE = 0x10000;
        private const int ERROR_ACCESS_DENIED = 5;
        private const int ERROR_NOT_ALL_ASSIGNED = 1300;
        private const uint TOKEN_ADJUST_PRIVILEGES = 0x20;
        private const uint TOKEN_QUERY = 0x8;
        private const uint SE_PRIVILEGE_ENABLED = 0x2;

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_PRIVILEGES
        {
            public uint Count;
            public LUID Luid;
            public uint Attributes;
        }

        [DllImport("advapi32.dll", EntryPoint = "RegCreateKeyExW", CharSet = CharSet.Unicode)]
        private static extern int RegCreateKeyEx(SafeRegistryHandle hKey, string subKey, int reserved, string? className,
            uint options, int access, IntPtr securityAttributes, out SafeRegistryHandle result, out int disposition);

        [DllImport("ntdll.dll")]
        private static extern int NtDeleteKey(SafeRegistryHandle hKey);

        [DllImport("ntdll.dll")]
        private static extern int RtlNtStatusToDosError(int status);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

        [DllImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool LookupPrivilegeValue(string? system, string name, out LUID luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, [MarshalAs(UnmanagedType.Bool)] bool disableAll,
            ref TOKEN_PRIVILEGES newState, int bufferLength, out TOKEN_PRIVILEGES previousState, out int returnLength);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, [MarshalAs(UnmanagedType.Bool)] bool disableAll,
            ref TOKEN_PRIVILEGES newState, int bufferLength, IntPtr previousState, IntPtr returnLength);
    }
}
