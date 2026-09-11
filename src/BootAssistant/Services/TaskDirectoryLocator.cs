namespace BootAssistant.Services;

/// <summary>
/// Task 目录固定位于程序（exe）所在目录下的 Task 文件夹，与 exe 同级。
/// </summary>
public static class TaskDirectoryLocator
{
    public const string FolderName = "Task";

    public static string Resolve() => Path.Combine(AppContext.BaseDirectory, FolderName);
}
