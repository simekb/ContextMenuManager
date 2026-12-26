using Microsoft.Win32;
using System;
using System.Security;
using System.Security.AccessControl;

#nullable enable

namespace ContextMenuManager.Methods
{
    public static class RegistryEx
    {
        public const string CLASSES_ROOT = "HKEY_CLASSES_ROOT";
        public const string CURRENT_USER = "HKEY_CURRENT_USER";
        public const string LOCAL_MACHINE = "HKEY_LOCAL_MACHINE";
        public const string CURRENT_CONFIG = "HKEY_CURRENT_CONFIG";
        public const string USERS = "HKEY_USERS";

        public const string HKCR = "HKCR";
        public const string HKCU = "HKCU";
        public const string HKLM = "HKLM";
        public const string HKCC = "HKCC";
        public const string HKU = "HKU";

        /// <summary>递归复制注册表项</summary>
        /// <remarks>逐项通过路径打开，使受保护的子项也能正确复制</remarks>
        public static void CopyTo(string srcPath, string dstPath)
        {
            using var srcKey = GetRegistryKey(srcPath)
                ?? throw new InvalidOperationException($"Registry key not found: {srcPath}");
            using var dstKey = GetRegistryKey(dstPath, true, true)
                ?? throw new InvalidOperationException($"Failed to create registry key: {dstPath}");
            foreach (var name in srcKey.GetValueNames())
            {
                // 不展开环境变量，否则REG_EXPAND_SZ会被永久写死为展开后的路径
                var value = srcKey.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value != null) dstKey.SetValue(name, value, srcKey.GetValueKind(name));
            }
            foreach (var name in srcKey.GetSubKeyNames())
            {
                CopyTo($@"{srcPath}\{name}", $@"{dstPath}\{name}");
            }
        }

        public static void MoveTo(string srcPath, string dstPath)
        {
            CopyTo(srcPath, dstPath);
            DeleteKeyTree(srcPath, true);
        }

        public static RegistryKey? CreateSubKey(this RegistryKey key, string subKeyName, bool writable)
        {
            using (key.CreateSubKey(subKeyName))
                return key.OpenSubKey(subKeyName, writable);
        }

        /// <summary>设置键值，项不存在时创建</summary>
        /// <remarks>用于替代Registry.SetValue，可写入受保护的注册表项</remarks>
        public static void SetValue(string regPath, string valueName, object value, RegistryValueKind kind = RegistryValueKind.Unknown)
        {
            using var key = GetRegistryKey(regPath, true, true)
                ?? throw new InvalidOperationException($"Failed to create registry key: {regPath}");
            key.SetValue(valueName, value, kind);
        }

        /// <summary>获取指定路径注册表项的上一级路径</summary>
        public static string GetParentPath(string regPath)
        {
            return regPath[..regPath.LastIndexOf('\\')];
        }

        /// <summary>获取指定路径注册表项的项名</summary>
        public static string GetKeyName(string regPath)
        {
            return regPath[(regPath.LastIndexOf('\\') + 1)..];
        }

        /// <summary>获取指定路径注册表项的根项项名</summary>
        public static string GetRootName(string regPath)
        {
            return regPath[..regPath.IndexOf('\\')];
        }

        /// <summary>获取不包含根项部分的注册表路径</summary>
        public static string GetPathWithoutRoot(string regPath)
        {
            return regPath[(regPath.IndexOf('\\') + 1)..];
        }

        /// <summary>删除指定路径的注册表项的指定名称的键值</summary>
        /// <param name="regPath">注册表项路径</param>
        /// <param name="valueName">要删除的键值名称</param>
        /// <param name="throwOnMissingValue">找不到键值时是否抛出异常</param>
        public static void DeleteValue(string regPath, string valueName, bool throwOnMissingValue = false)
        {
            using var key = GetRegistryKey(regPath, true);
            key?.DeleteValue(valueName, throwOnMissingValue);
        }

        /// <summary>递归删除指定注册表项及所有子项</summary>
        /// <param name="regPath">注册表路径</param>
        /// <param name="throwOnMissingKey">找不到注册表项或者没有操作权限时是否抛出异常</param>
        public static void DeleteKeyTree(string regPath, bool throwOnMissingKey = false)
        {
            var dirPath = GetParentPath(regPath);
            var keyName = GetKeyName(regPath);
            try
            {
                // 项名为空时DeleteSubKeyTree会删除父项本身
                if (string.IsNullOrWhiteSpace(keyName)) throw new ArgumentException("Empty registry key name.", nameof(regPath));
                try
                {
                    using var dirKey = GetRegistryKeyDirectly(dirPath, true);
                    dirKey?.DeleteSubKeyTree(keyName);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
                {
                    PrivilegedRegistry.DeleteTree(regPath);
                }
            }
            catch (Exception)
            {
                if (throwOnMissingKey) throw;
            }
        }

        /// <summary>获取指定注册表路径的根项RegistryKey和不包含根项部分的注册表路径</summary>
        /// <param name="regPath">注册表路径</param>
        /// <param name="root">成功解析返回一个RegistryKey，否则抛出异常</param>
        /// <param name="subRegPath">不包含根项的注册表路径</param>
        public static void GetRootAndSubRegPath(string regPath, out RegistryKey root, out string subRegPath)
        {
            string rootPath;
            var index = regPath.IndexOf('\\');
            if (index > 0)
            {
                rootPath = regPath[..index].ToUpper();
                subRegPath = regPath[(index + 1)..];
            }
            else
            {
                rootPath = regPath;
                subRegPath = string.Empty;
            }
            root = rootPath switch
            {
                HKCR or CLASSES_ROOT => Registry.ClassesRoot,
                HKCU or CURRENT_USER => Registry.CurrentUser,
                HKLM or LOCAL_MACHINE => Registry.LocalMachine,
                HKU or USERS => Registry.Users,
                HKCC or CURRENT_CONFIG => Registry.CurrentConfig,
                _ => throw new ArgumentNullException(regPath),
            };
        }

        /// <summary>获取指定注册表项路径的RegistryKey</summary>
        /// <param name="regPath">注册表项路径</param>
        /// <param name="writable">写入访问权限</param>
        /// <param name="create">是否创建新项</param>
        /// <remarks>
        /// 没有权限时改用备份/还原语义打开，不会改变注册表项的所有者和权限。
        /// 此时返回值的Name属性为空，需要路径时请使用传入的regPath
        /// </remarks>
        public static RegistryKey? GetRegistryKey(string regPath, bool writable = false, bool create = false)
        {
            try
            {
                return GetRegistryKeyDirectly(regPath, writable, create);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
            {
                return PrivilegedRegistry.Open(regPath, create);
            }
        }

        private static RegistryKey? GetRegistryKeyDirectly(string regPath, bool writable = false, bool create = false)
        {
            GetRootAndSubRegPath(regPath, out var root, out var keyPath);
            return create ? root.CreateSubKey(keyPath, writable) : root.OpenSubKey(keyPath, writable);
        }

        public static RegistryKey? GetRegistryKey(string regPath, RegistryKeyPermissionCheck check, RegistryRights rights)
        {
            GetRootAndSubRegPath(regPath, out var root, out var keyPath);
            return root.OpenSubKey(keyPath, check, rights);
        }
    }
}
