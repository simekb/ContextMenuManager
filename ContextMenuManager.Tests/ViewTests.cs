using ContextMenuManager.Methods;
using ContextMenuManager.Views;
using System;
using System.Threading;
using System.Windows;
using Xunit;

namespace ContextMenuManager.Tests
{
    public sealed class ViewTests
    {
        /// <summary>设置页和关于页在点开时才加载，启动测试无法发现其中的XAML错误</summary>
        [Fact]
        public void LazyPagesLoadAndLayOut()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    AppString.LoadStrings();
                    using var app = new App();
                    var settings = new AppSettingView();
                    settings.RefreshFromConfig();
                    foreach (var view in new FrameworkElement[] { settings, new AboutAppView() })
                    {
                        view.Measure(new Size(900, 5000));
                        view.Arrange(new Rect(0, 0, 900, 5000));
                        view.UpdateLayout();
                        Assert.True(view.DesiredSize.Height > 100);
                    }
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);
        }
    }
}
