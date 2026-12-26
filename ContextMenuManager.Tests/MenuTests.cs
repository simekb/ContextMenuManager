using ContextMenuManager.Methods;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Threading;
using Xunit;

namespace ContextMenuManager.Tests
{
    public sealed class MenuTests
    {
        [Fact]
        public void ClassicMenuCoversEveryComponentAndReverts()
        {
            var original = ClassicContextMenu.IsEnabled;
            try
            {
                ClassicContextMenu.SetEnabled(true);
                Assert.True(ClassicContextMenu.IsEnabled);
                // 旧版程序只写入第一项的情况应视为未启用
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\CLSID\{ClassicContextMenu.Clsids[1]}");
                Assert.False(ClassicContextMenu.IsEnabled);
                ClassicContextMenu.SetEnabled(false);
                foreach (var clsid in ClassicContextMenu.Clsids)
                {
                    using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\CLSID\{clsid}");
                    Assert.Null(key);
                }
            }
            finally { ClassicContextMenu.SetEnabled(original); }
        }

        [Fact]
        public void ParsesPackagedVerbsAcrossManifestNamespaces()
        {
            const string xml = """
                <Package xmlns:desktop4="urn:4" xmlns:desktop5="urn:5" xmlns:desktop10="urn:10"><Applications><Application><Extensions>
                <desktop4:Extension Category="windows.fileExplorerContextMenus"><desktop4:FileExplorerContextMenus>
                  <desktop5:ItemType Type="Directory"><desktop5:Verb Id="Open" Clsid="d28d30e7-17f3-41d9-93f0-9bae6dc4884b" /></desktop5:ItemType>
                  <desktop10:ItemType Type="*"><desktop10:Verb Id="Bad" Clsid="nope" /></desktop10:ItemType>
                </desktop4:FileExplorerContextMenus></desktop4:Extension></Extensions></Application></Applications></Package>
                """;
            var verb = Assert.Single(PackagedMenuCatalog.ParseManifest(xml, "App_1_x64__abc", "App"));
            Assert.Equal(("Directory", "Open", new Guid("d28d30e7-17f3-41d9-93f0-9bae6dc4884b")), (verb.ItemType, verb.Id, verb.Clsid));
        }

        [Fact]
        public void DefaultDictionariesAreBuiltIn()
        {
            XmlDicHelper.ReloadDics();
            Assert.NotEmpty(XmlDicHelper.EnhanceMenuPathDic);
            Assert.NotEmpty(XmlDicHelper.DetailedEditGuidDic);
            Assert.NotNull(XmlDicHelper.UwpModeItemsDic[0].DocumentElement);
            // 应用包名只能从内置的名称字典中得知
            Assert.Equal("Microsoft.WindowsTerminal", GuidInfo.GetUwpName(new Guid("9f156763-7844-4dc4-b2b1-901f640f5155")));
            Assert.False(Directory.Exists($@"{AppConfig.DicsDir}\Web"));
        }

        [Fact]
        public void MissingPackageHasNoPath()
        {
            Assert.Null(UwpHelper.GetPackageName("No.Such.Package"));
            Assert.Null(UwpHelper.GetFilePath("No.Such.Package", Guid.NewGuid()));
        }

        [Fact]
        public void LoadsStringIconWithResourceIdOne()
        {
            // 图标索引-1走LoadLibraryEx分支，不存在的文件不应抛出异常
            Assert.Null(ResourceIcon.GetIcon(@"C:\missing\file.dll", -1));
            using var icon = ResourceIcon.GetIcon(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\regedit.exe"), 0);
            Assert.NotNull(icon);
        }

        /// <summary>完整遍历主页各场景（与界面加载相同的读取路径），系统注册表项的权限不得有任何变化</summary>
        [Fact]
        public void ScanningAllHomeScenesDoesNotTouchSystemPermissions()
        {
            string[] roots = [@"*", "Folder", "Directory", @"Directory\Background", "DesktopBackground", "Drive", "AllFilesystemObjects",
                @"CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}", @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}", "exefile", "Unknown"];
            var before = Snapshot(roots);
            // 必须包含TrustedInstaller所有的系统菜单项，否则本测试没有意义
            Assert.Contains(before.Values, sddl => sddl.StartsWith("O:S-1-5-80-956008885-"));
            Exception error = null;
            var count = 0;
            var thread = new Thread(() =>
            {
                try
                {
                    AppString.LoadStrings();
                    XmlDicHelper.ReloadDics();
                    var scenes = new List<Scenes> { Scenes.File, Scenes.Folder, Scenes.Directory, Scenes.Background, Scenes.Desktop,
                        Scenes.Drive, Scenes.AllObjects, Scenes.Computer, Scenes.RecycleBin, Scenes.Library, Scenes.ExeFile, Scenes.UnknownType };
                    var helper = new BackupHelper();
                    helper.BackupItems([.. BackupHelper.GetBackupRestoreScenesText(scenes)], BackupMode.All, new Controls.LoadingDialogInterface());
                    count = helper.backupCount;
                    File.Delete(helper.filePath);
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);
            Assert.True(count > 0);
            Assert.Equal(before, Snapshot(roots));
        }

        private static SortedDictionary<string, string> Snapshot(IEnumerable<string> roots)
        {
            var result = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Visit(string path)
            {
                using var key = Registry.LocalMachine.OpenSubKey(path);
                if (key == null) return;
                var sections = AccessControlSections.Owner | AccessControlSections.Access;
                result[path] = key.GetAccessControl(sections).GetSecurityDescriptorSddlForm(sections);
                foreach (var name in key.GetSubKeyNames()) Visit($@"{path}\{name}");
            }
            foreach (var root in roots) Visit($@"SOFTWARE\Classes\{root}");
            return result;
        }
    }
}
