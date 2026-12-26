using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace ContextMenuManager.Methods
{
    /// <summary>打包应用（AppX/MSIX）在清单中声明的一个右键菜单项</summary>
    internal sealed record PackagedMenuVerb(string PackageFullName, string DisplayName, string ItemType, string Id, Guid Clsid);

    /// <summary>从已安装应用包的清单中发现右键菜单项</summary>
    /// <remarks>此类菜单项不写入shell/shellex注册表项，只能从AppxManifest.xml中得知</remarks>
    internal static class PackagedMenuCatalog
    {
        private static Lazy<PackagedMenuVerb[]> verbs = new(Load);

        public static void Reload() => verbs = new(Load);

        public static PackagedMenuVerb Find(Guid clsid) => verbs.Value.FirstOrDefault(verb => verb.Clsid == clsid);

        /// <summary>获取指定场景的菜单项，扩展名仅用于自选扩展名场景</summary>
        public static IEnumerable<PackagedMenuVerb> GetVerbs(Scenes scene, string extension = null)
        {
            var itemType = scene switch
            {
                Scenes.File => "*",
                Scenes.Directory => "Directory",
                Scenes.Background or Scenes.Desktop => @"Directory\Background",
                Scenes.Drive => "Drive",
                Scenes.CustomExtension => extension,
                _ => null,
            };
            return string.IsNullOrEmpty(itemType) ? []
                : verbs.Value.Where(verb => verb.ItemType.Equals(itemType, StringComparison.OrdinalIgnoreCase));
        }

        private static PackagedMenuVerb[] Load()
        {
            var list = new List<PackagedMenuVerb>();
            if (WinOsVersion.Current < WinOsVersion.Win10) return [];
            try
            {
                using var packagesKey = RegistryEx.GetRegistryKey(UwpHelper.PackagesRegPath);
                foreach (var fullName in packagesKey?.GetSubKeyNames() ?? [])
                {
                    // 单个应用包损坏不应影响其他应用
                    try
                    {
                        using var key = packagesKey.OpenSubKey(fullName);
                        var dirPath = key?.GetValue("Path")?.ToString();
                        if (string.IsNullOrEmpty(dirPath)) continue;
                        var manifestPath = Path.Combine(dirPath, "AppxManifest.xml");
                        if (!File.Exists(manifestPath)) continue;
                        var xml = File.ReadAllText(manifestPath);
                        if (!xml.Contains("FileExplorerContextMenus", StringComparison.OrdinalIgnoreCase)) continue;
                        list.AddRange(ParseManifest(xml, fullName, GetDisplayName(key.GetValue("DisplayName")?.ToString(), fullName)));
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"{fullName}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
            return [.. list];
        }

        internal static List<PackagedMenuVerb> ParseManifest(string xml, string fullName, string displayName)
        {
            using var reader = XmlReader.Create(new StringReader(xml),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            // 不同版本的清单使用不同的命名空间(desktop4、desktop5、desktop10...)，只比较本地名称
            var query = from menus in XDocument.Load(reader).Descendants()
                        where menus.Name.LocalName.Equals("FileExplorerContextMenus", StringComparison.OrdinalIgnoreCase)
                        from itemType in menus.Elements()
                        where itemType.Name.LocalName == "ItemType"
                        from verb in itemType.Elements()
                        where verb.Name.LocalName == "Verb"
                        let clsid = Guid.TryParse(verb.Attribute("Clsid")?.Value, out var guid) ? guid : Guid.Empty
                        where clsid != Guid.Empty
                        select new PackagedMenuVerb(fullName, displayName,
                            itemType.Attribute("Type")?.Value ?? string.Empty, verb.Attribute("Id")?.Value ?? string.Empty, clsid);
            return [.. query];
        }

        private static string GetDisplayName(string name, string fullName)
        {
            if (name?.StartsWith('@') == true) name = ResourceString.GetDirectString(name);
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase))
                name = fullName.Split('_')[0];
            return name;
        }
    }
}
