using ContextMenuManager.Controls;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Xml;

namespace ContextMenuManager.Methods
{
    internal sealed class Updater
    {
        /// <summary>定期检查更新</summary>
        /// <remarks>仅提示新版本，不自动改写字典：字典内容会成为以用户身份执行的菜单命令</remarks>
        public static void PeriodicUpdate()
        {
            var day = AppConfig.UpdateFrequency;
            if (day == -1) return;//自动检测更新频率为-1则从不自动检查更新
            //如果上次检测更新时间加上时间间隔早于或等于今天以前就进行更新操作
            var time = AppConfig.LastCheckUpdateTime.AddDays(day);
            //time = DateTime.Today;//测试用
            if (time <= DateTime.Today) _ = Task.Run(() => UpdateApp(false));
        }

        /// <summary>更新程序以及程序字典</summary>
        /// <param name="isManual">是否为手动点击更新</param>
        public static void Update(bool isManual)
        {
            _ = UpdateText(isManual);
            _ = UpdateApp(isManual);
        }

        /// <summary>检查程序更新，有新版本时打开发布页面</summary>
        /// <remarks>发布文件没有签名可供校验，因此不自动下载并以管理员身份运行</remarks>
        /// <param name="isManual">是否为手动点击更新</param>
        private static async Task UpdateApp(bool isManual)
        {
            AppConfig.LastCheckUpdateTime = DateTime.Today;
            using var client = new UAWebClient();
            var url = AppConfig.RequestUseGithub ? AppConfig.GithubLatestApi : AppConfig.GiteeLatestApi;
            var doc = await client.GetWebJsonToXmlAsync(url);
            if (doc == null)
            {
                if (isManual)
                {
                    if (AppMessageBox.Show(AppString.Message.WebDataReadFailed + "\r\n"
                        + AppString.Message.OpenWebUrl, null, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                    url = AppConfig.RequestUseGithub ? AppConfig.GithubLatest : AppConfig.GiteeReleases;
                    ExternalProgram.OpenWebUrl(url);
                }
                return;
            }
            var root = doc.FirstChild;
            var tagNameXN = root.SelectSingleNode("tag_name");
            if (!Version.TryParse(tagNameXN?.InnerText.TrimStart('v', 'V'), out var webVer))
            {
                if (isManual) AppMessageBox.Show(AppString.Message.WebDataReadFailed);
                return;
            }
            var appVer = InfoHelper.ProductVersion;
#if DEBUG
            appVer = new Version(0, 0, 0, 0);//测试用
#endif
            if (appVer >= webVer)
            {
                if (isManual) AppMessageBox.Show(AppString.Message.VersionIsLatest, null,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                var bodyXN = root.SelectSingleNode("body");
                var info = AppString.Message.UpdateInfo.Replace("%v1", appVer.ToString()).Replace("%v2", webVer.ToString());
                info += "\r\n\r\n" + MachinedInfo(bodyXN?.InnerText ?? string.Empty);
                if (AppMessageBox.Show(info, AppString.General.AppName, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    ExternalProgram.OpenWebUrl(AppConfig.RequestUseGithub ? AppConfig.GithubLatest : AppConfig.GiteeReleases);
                }
            }
        }

        /// <summary>更新程序字典</summary>
        /// <param name="isManual">是否为手动点击更新</param>
        private static async Task UpdateText(bool isManual)
        {
            string dirUrl;
            string[] filePaths;
            async Task WriteFiles(string dirName, string[] paths, Action<string, string> callback)
            {
                string succeeded = "", failed = "";
                foreach (var filePath in paths)
                {
                    using var client = new UAWebClient();
                    var fileUrl = $"{dirUrl}/{Path.GetFileName(filePath)}";
                    var flag = await client.WebStringToFileAsync(filePath, fileUrl);
                    var item = "\r\n ● " + Path.GetFileName(filePath);
                    if (flag) succeeded += item;
                    else failed += item;
                }
                dirName = "\r\n\r\n" + dirName + ":";
                if (succeeded != "") succeeded = dirName + succeeded;
                if (failed != "") failed = dirName + failed;
                callback(succeeded, failed);
            }

            string succeeded1 = "", failed1 = "", succeeded2 = "", failed2 = "";

            dirUrl = AppConfig.RequestUseGithub ? AppConfig.GithubTexts : AppConfig.GiteeTexts;
            filePaths = new[]
            {
                AppConfig.WebGuidInfosDic, AppConfig.WebEnhanceMenusDic,
                AppConfig.WebDetailedEditDic, AppConfig.WebUwpModeItemsDic
            };
            await WriteFiles("Dictionaries", filePaths, (s, f) => { succeeded1 = s; failed1 = f; });

            dirUrl = AppConfig.RequestUseGithub ? AppConfig.GithubLangsRawDir : AppConfig.GiteeLangsRawDir;
            filePaths = Directory.GetFiles(AppConfig.LangsDir, "*.ini");
            await WriteFiles("Languages", filePaths, (s, f) => { succeeded2 = s; failed2 = f; });

            if (isManual)
            {
                var failed = failed1 + failed2;
                var succeeded = succeeded1 + succeeded2;
                if (failed != "") AppMessageBox.Show(AppString.Message.WebDataReadFailed + failed);
                if (succeeded != "") AppMessageBox.Show(AppString.Message.DicUpdateSucceeded + succeeded, null,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>加工处理更新信息，去掉标题头</summary>
        private static string MachinedInfo(string info)
        {
            var str = string.Empty;
            var lines = info.Split(["\r\n", "\n"], StringSplitOptions.None);
            for (var m = 0; m < lines.Length; m++)
            {
                var line = lines[m];
                for (var n = 1; n <= 6; n++)
                {
                    if (line.StartsWith(new string('#', n) + ' '))
                    {
                        line = line[(n + 1)..];
                        break;
                    }
                }
                str += line + "\r\n";
            }
            return str;
        }
    }
}