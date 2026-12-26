using Microsoft.Win32;
using System;

namespace ContextMenuManager.Methods
{
    /// <summary>Win11下切换Win10经典右键菜单（仅当前用户）</summary>
    /// <remarks>原理是用空的InprocServer32遮蔽新版菜单的COM组件，使Explorer回退到经典菜单</remarks>
    internal static class ClassicContextMenu
    {
        public static readonly string[] Clsids =
        [
            "{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}",
            "{51668040-5e31-4023-bbe3-149163bd80f1}", // 较新的Win11版本（26200.9974起有反馈）改用此组件
        ];

        private const string ClsidPath = @"Software\Classes\CLSID";

        /// <summary>全部组件都已遮蔽才算启用，以便旧版程序只写入一项时用户能重新启用</summary>
        public static bool IsEnabled => Array.TrueForAll(Clsids, clsid =>
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{ClsidPath}\{clsid}\InprocServer32");
            return key?.GetValue("") is "";
        });

        public static void SetEnabled(bool enabled)
        {
            foreach (var clsid in Clsids)
            {
                if (enabled)
                {
                    using var key = Registry.CurrentUser.CreateSubKey($@"{ClsidPath}\{clsid}\InprocServer32");
                    key.SetValue("", "", RegistryValueKind.String);
                }
                else Registry.CurrentUser.DeleteSubKeyTree($@"{ClsidPath}\{clsid}", false);
            }
        }
    }
}
