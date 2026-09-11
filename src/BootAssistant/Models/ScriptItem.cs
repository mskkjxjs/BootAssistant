using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BootAssistant.Models;

/// <summary>
/// Task 目录下的一个 ps1 脚本，以及它被关联到哪个 bat 文件、需要延迟多久启动。
/// </summary>
public partial class ScriptItem : ObservableObject
{
    public ScriptItem(string fileName, string fullPath, string comment)
    {
        FileName = fileName;
        FullPath = fullPath;
        Comment = comment;
    }

    /// <summary>脚本文件名（含 .ps1 扩展名）。</summary>
    public string FileName { get; }

    /// <summary>脚本完整路径。</summary>
    public string FullPath { get; }

    /// <summary>从脚本头部注释中提取的说明文字，可能为空。</summary>
    public string Comment { get; }

    /// <summary>是否写入 Login.bat。</summary>
    [ObservableProperty]
    private bool _inLogin;

    /// <summary>是否写入 Cron.bat。</summary>
    [ObservableProperty]
    private bool _inCron;

    /// <summary>
    /// 延迟启动的秒数，0 表示立即启动。
    /// 类型为 decimal 是为了直接对应 NumericUpDown 的绑定类型。
    /// </summary>
    [ObservableProperty]
    private decimal _delaySeconds;

    /// <summary>列表中的“运行”按钮命令，由 ViewModel 注入。</summary>
    public ICommand? RunCommand { get; set; }

    /// <summary>列表中的“编辑”按钮命令，由 ViewModel 注入。</summary>
    public ICommand? EditCommand { get; set; }
}
