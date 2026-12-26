using System;
using System.Collections.Generic;
using System.Xml;

namespace ContextMenuManager.Methods
{
    /// <summary>列出各场景中的打包应用菜单项，供界面显示和备份恢复共用</summary>
    internal static class UwpModeItems
    {
        public static List<Guid> GetGuids(Scenes scene, string extension = null)
        {
            var guids = new List<Guid>();
            void Add(Guid guid)
            {
                if (!guids.Contains(guid) && GuidInfo.GetFilePath(guid) != null) guids.Add(guid);
            }

            foreach (var doc in XmlDicHelper.UwpModeItemsDic)
            {
                if (doc?.DocumentElement == null) continue;
                foreach (XmlNode sceneXN in doc.DocumentElement.ChildNodes)
                {
                    if (sceneXN.Name != scene.ToString()) continue;
                    foreach (XmlNode itemXN in sceneXN.ChildNodes)
                    {
                        if (itemXN is XmlElement itemXE && Guid.TryParse(itemXE.GetAttribute("Guid"), out var guid)) Add(guid);
                    }
                }
            }
            foreach (var verb in PackagedMenuCatalog.GetVerbs(scene, extension)) Add(verb.Clsid);
            return guids;
        }
    }
}
