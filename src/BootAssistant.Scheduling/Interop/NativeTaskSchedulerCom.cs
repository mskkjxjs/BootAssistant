using System.Runtime.InteropServices;

namespace BootAssistant.Scheduling.Interop;

/// <summary>
/// Zero-reflection, Native AOT compatible COM VTable bindings for Windows Task Scheduler 2.0 (<c>taskschd.dll</c>).
/// </summary>
internal static unsafe partial class NativeTaskSchedulerCom
{
    private static readonly Guid ClsidTaskScheduler = new("0f87369f-a4e5-4cfc-bd3e-73e6154572dd");
    private static readonly Guid IidITaskService = new("2faba4c7-4da9-4013-9697-20cc3fd40f85");

    private const uint ClsctxInprocServer = 0x1;
    private const int TaskCreateOrUpdate = 6;
    private const int TaskUpdate = 4;
    private const int TaskEnumHidden = 1;
    private const int TaskLogonNone = 0;
    private const int HResultFileNotFound = unchecked((int)0x80070002);
    private const int HResultPathNotFound = unchecked((int)0x80070003);
    private const int HResultAlreadyExists = unchecked((int)0x800700B7);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out IntPtr ppv);

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct ComVariant
    {
        [FieldOffset(0)]
        public ushort Vt;

        [FieldOffset(8)]
        public int IntVal;

        [FieldOffset(8)]
        public IntPtr PtrVal;

        public static ComVariant Empty => default;

        public static ComVariant FromInt32(int value) => new()
        {
            Vt = 3, // VT_I4
            IntVal = value,
        };
    }

    public sealed class TaskServiceSession : IDisposable
    {
        private IntPtr _taskService;
        private readonly bool _shouldUninit;

        private TaskServiceSession(IntPtr taskService, bool shouldUninit)
        {
            _taskService = taskService;
            _shouldUninit = shouldUninit;
        }

        public static TaskServiceSession ConnectLocal()
        {
            // COINIT_MULTITHREADED = 0; RPC_E_CHANGED_MODE (0x80010106) means thread already initialized STA (e.g. UI thread), which is fine!
            int hrInit = CoInitializeEx(IntPtr.Zero, 0);
            bool shouldUninit = hrInit >= 0;

            int hrCreate = CoCreateInstance(in ClsidTaskScheduler, IntPtr.Zero, ClsctxInprocServer, in IidITaskService, out IntPtr service);
            if (hrCreate < 0)
            {
                if (shouldUninit)
                {
                    CoUninitialize();
                }

                Marshal.ThrowExceptionForHR(hrCreate);
            }

            try
            {
                // Slot 10: ITaskService::Connect(VARIANT serverName, VARIANT user, VARIANT domain, VARIANT password)
                void** vtbl = *(void***)service;
                var connectFn = (delegate* unmanaged[Stdcall]<IntPtr, ComVariant, ComVariant, ComVariant, ComVariant, int>)vtbl[10];
                int hrConnect = connectFn(service, ComVariant.Empty, ComVariant.Empty, ComVariant.Empty, ComVariant.Empty);
                Marshal.ThrowExceptionForHR(hrConnect);
                return new TaskServiceSession(service, shouldUninit);
            }
            catch
            {
                ReleaseComPtr(ref service);
                if (shouldUninit)
                {
                    CoUninitialize();
                }

                throw;
            }
        }

        public IntPtr OpenOrCreateFolder(string folderPath, bool createIfMissing)
        {
            string normalized = NormalizeFolderPath(folderPath);
            IntPtr folder = TryGetFolder(normalized);
            if (folder != IntPtr.Zero || !createIfMissing)
            {
                return folder;
            }

            IntPtr root = TryGetFolder(@"\");
            if (root == IntPtr.Zero)
            {
                Marshal.ThrowExceptionForHR(HResultPathNotFound);
            }

            try
            {
                string subPath = normalized.TrimStart('\\');
                IntPtr bstrSub = Marshal.StringToBSTR(subPath);
                try
                {
                    // Slot 11: ITaskFolder::CreateFolder(BSTR subFolderName, VARIANT sddl, ITaskFolder** ppFolder)
                    void** vtbl = *(void***)root;
                    var createFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ComVariant, IntPtr*, int>)vtbl[11];
                    IntPtr created = IntPtr.Zero;
                    int hr = createFn(root, bstrSub, ComVariant.Empty, &created);
                    if (hr == HResultAlreadyExists)
                    {
                        return TryGetFolder(normalized);
                    }

                    Marshal.ThrowExceptionForHR(hr);
                    return created;
                }
                finally
                {
                    Marshal.FreeBSTR(bstrSub);
                }
            }
            finally
            {
                ReleaseComPtr(ref root);
            }
        }

        public IntPtr TryGetFolder(string folderPath)
        {
            IntPtr bstrPath = Marshal.StringToBSTR(NormalizeFolderPath(folderPath));
            try
            {
                // Slot 7: ITaskService::GetFolder(BSTR path, ITaskFolder** ppFolder)
                void** vtbl = *(void***)_taskService;
                var getFolderFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)vtbl[7];
                IntPtr folder = IntPtr.Zero;
                int hr = getFolderFn(_taskService, bstrPath, &folder);
                if (hr is HResultFileNotFound or HResultPathNotFound)
                {
                    return IntPtr.Zero;
                }

                Marshal.ThrowExceptionForHR(hr);
                return folder;
            }
            finally
            {
                Marshal.FreeBSTR(bstrPath);
            }
        }

        public void RegisterTaskXml(string folderPath, string taskName, string xml, bool updateOnly = false)
        {
            IntPtr folder = OpenOrCreateFolder(folderPath, createIfMissing: !updateOnly);
            if (folder == IntPtr.Zero)
            {
                Marshal.ThrowExceptionForHR(HResultPathNotFound);
            }
            try
            {
                IntPtr bstrName = Marshal.StringToBSTR(taskName);
                IntPtr bstrXml = Marshal.StringToBSTR(xml);
                IntPtr regTask = IntPtr.Zero;
                try
                {
                    // Slot 16: ITaskFolder::RegisterTask(BSTR path, BSTR xmlText, LONG flags, VARIANT userId, VARIANT password, TASK_LOGON_TYPE logonType, VARIANT sddl, IRegisteredTask** ppTask)
                    void** vtbl = *(void***)folder;
                    var registerFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int, ComVariant, ComVariant, int, ComVariant, IntPtr*, int>)vtbl[16];
                    int hr = registerFn(
                        folder,
                        bstrName,
                        bstrXml,
                        updateOnly ? TaskUpdate : TaskCreateOrUpdate,
                        ComVariant.Empty,
                        ComVariant.Empty,
                        TaskLogonNone,
                        ComVariant.Empty,
                        &regTask);
                    Marshal.ThrowExceptionForHR(hr);
                }
                finally
                {
                    ReleaseComPtr(ref regTask);
                    Marshal.FreeBSTR(bstrXml);
                    Marshal.FreeBSTR(bstrName);
                }
            }
            finally
            {
                ReleaseComPtr(ref folder);
            }
        }

        public List<RegisteredTaskSnapshot> ListTasks(string folderPath)
        {
            List<RegisteredTaskSnapshot> list = [];
            IntPtr folder = TryGetFolder(folderPath);
            if (folder == IntPtr.Zero)
            {
                return list;
            }

            IntPtr collection = IntPtr.Zero;
            try
            {
                // Slot 14: ITaskFolder::GetTasks(LONG flags, IRegisteredTaskCollection** ppTasks)
                void** folderVtbl = *(void***)folder;
                var getTasksFn = (delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)folderVtbl[14];
                int hr = getTasksFn(folder, TaskEnumHidden, &collection);
                Marshal.ThrowExceptionForHR(hr);

                // Slot 7: IRegisteredTaskCollection::get_Count(LONG* pCount)
                void** colVtbl = *(void***)collection;
                var getCountFn = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)colVtbl[7];
                var getItemFn = (delegate* unmanaged[Stdcall]<IntPtr, ComVariant, IntPtr*, int>)colVtbl[8];

                int count = 0;
                Marshal.ThrowExceptionForHR(getCountFn(collection, &count));

                for (int i = 1; i <= count; i++)
                {
                    IntPtr item = IntPtr.Zero;
                    int hrItem = getItemFn(collection, ComVariant.FromInt32(i), &item);
                    if (hrItem < 0 || item == IntPtr.Zero)
                    {
                        continue;
                    }

                    try
                    {
                        list.Add(ReadTaskSnapshot(item));
                    }
                    finally
                    {
                        ReleaseComPtr(ref item);
                    }
                }
            }
            finally
            {
                ReleaseComPtr(ref collection);
                ReleaseComPtr(ref folder);
            }

            return list;
        }

        public RegisteredTaskSnapshot? TryGetTask(string folderPath, string taskName)
        {
            IntPtr folder = TryGetFolder(folderPath);
            if (folder == IntPtr.Zero)
            {
                return null;
            }

            IntPtr bstrName = Marshal.StringToBSTR(taskName);
            IntPtr item = IntPtr.Zero;
            try
            {
                // Slot 13: ITaskFolder::GetTask(BSTR path, IRegisteredTask** ppTask)
                void** folderVtbl = *(void***)folder;
                var getTaskFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)folderVtbl[13];
                int hr = getTaskFn(folder, bstrName, &item);
                if (hr is HResultFileNotFound or HResultPathNotFound || item == IntPtr.Zero)
                {
                    return null;
                }

                Marshal.ThrowExceptionForHR(hr);
                return ReadTaskSnapshot(item);
            }
            finally
            {
                ReleaseComPtr(ref item);
                Marshal.FreeBSTR(bstrName);
                ReleaseComPtr(ref folder);
            }
        }

        public void SetTaskEnabled(string folderPath, string taskName, bool enabled)
        {
            IntPtr folder = TryGetFolder(folderPath);
            if (folder == IntPtr.Zero)
            {
                return;
            }

            IntPtr bstrName = Marshal.StringToBSTR(taskName);
            IntPtr item = IntPtr.Zero;
            try
            {
                void** folderVtbl = *(void***)folder;
                var getTaskFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)folderVtbl[13];
                int hr = getTaskFn(folder, bstrName, &item);
                if (hr is HResultFileNotFound or HResultPathNotFound || item == IntPtr.Zero)
                {
                    return;
                }

                Marshal.ThrowExceptionForHR(hr);

                // Slot 11: IRegisteredTask::put_Enabled(VARIANT_BOOL enabled) (-1 = VARIANT_TRUE, 0 = VARIANT_FALSE)
                void** itemVtbl = *(void***)item;
                var putEnabledFn = (delegate* unmanaged[Stdcall]<IntPtr, short, int>)itemVtbl[11];
                Marshal.ThrowExceptionForHR(putEnabledFn(item, enabled ? (short)-1 : (short)0));
            }
            finally
            {
                ReleaseComPtr(ref item);
                Marshal.FreeBSTR(bstrName);
                ReleaseComPtr(ref folder);
            }
        }

        public void RunTaskNow(string folderPath, string taskName)
        {
            IntPtr folder = TryGetFolder(folderPath);
            if (folder == IntPtr.Zero)
            {
                Marshal.ThrowExceptionForHR(HResultPathNotFound);
            }

            IntPtr bstrName = Marshal.StringToBSTR(taskName);
            IntPtr item = IntPtr.Zero;
            IntPtr running = IntPtr.Zero;
            try
            {
                void** folderVtbl = *(void***)folder;
                var getTaskFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)folderVtbl[13];
                Marshal.ThrowExceptionForHR(getTaskFn(folder, bstrName, &item));

                // Slot 12: IRegisteredTask::Run(VARIANT params, IRunningTask** ppRunningTask)
                void** itemVtbl = *(void***)item;
                var runFn = (delegate* unmanaged[Stdcall]<IntPtr, ComVariant, IntPtr*, int>)itemVtbl[12];
                Marshal.ThrowExceptionForHR(runFn(item, ComVariant.Empty, &running));
            }
            finally
            {
                ReleaseComPtr(ref running);
                ReleaseComPtr(ref item);
                Marshal.FreeBSTR(bstrName);
                ReleaseComPtr(ref folder);
            }
        }

        public bool DeleteTaskIfExists(string folderPath, string taskName)
        {
            IntPtr folder = TryGetFolder(folderPath);
            if (folder == IntPtr.Zero)
            {
                return false;
            }

            IntPtr bstrName = Marshal.StringToBSTR(taskName);
            try
            {
                // Slot 15: ITaskFolder::DeleteTask(BSTR name, LONG flags)
                void** folderVtbl = *(void***)folder;
                var delFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int>)folderVtbl[15];
                int hr = delFn(folder, bstrName, 0);
                if (hr is HResultFileNotFound or HResultPathNotFound)
                {
                    return false;
                }

                Marshal.ThrowExceptionForHR(hr);
                return true;
            }
            finally
            {
                Marshal.FreeBSTR(bstrName);
                ReleaseComPtr(ref folder);
            }
        }

        public void DeleteFolderAndAllTasks(string folderPath)
        {
            string normalized = NormalizeFolderPath(folderPath);
            if (normalized == @"\")
            {
                throw new InvalidOperationException("Refusing to delete root Task Scheduler folder.");
            }

            List<RegisteredTaskSnapshot> existing = ListTasks(normalized);
            foreach (RegisteredTaskSnapshot snap in existing)
            {
                DeleteTaskIfExists(normalized, snap.Name);
            }

            IntPtr root = TryGetFolder(@"\");
            if (root == IntPtr.Zero)
            {
                return;
            }

            IntPtr bstrSub = Marshal.StringToBSTR(normalized.TrimStart('\\'));
            try
            {
                // Slot 12: ITaskFolder::DeleteFolder(BSTR subFolderName, LONG flags)
                void** rootVtbl = *(void***)root;
                var delFolderFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int>)rootVtbl[12];
                int hr = delFolderFn(root, bstrSub, 0);
                if (hr is HResultFileNotFound or HResultPathNotFound)
                {
                    return;
                }

                // Ignore non-empty error if sub-folders exist
            }
            finally
            {
                Marshal.FreeBSTR(bstrSub);
                ReleaseComPtr(ref root);
            }
        }

        private static RegisteredTaskSnapshot ReadTaskSnapshot(IntPtr item)
        {
            void** vtbl = *(void***)item;
            var getNameFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)vtbl[7];
            var getPathFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)vtbl[8];
            var getStateFn = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)vtbl[9];
            var getEnabledFn = (delegate* unmanaged[Stdcall]<IntPtr, short*, int>)vtbl[10];
            var getLastRunFn = (delegate* unmanaged[Stdcall]<IntPtr, double*, int>)vtbl[15];
            var getLastResultFn = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)vtbl[16];
            var getMissedFn = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)vtbl[17];
            var getNextRunFn = (delegate* unmanaged[Stdcall]<IntPtr, double*, int>)vtbl[18];
            var getXmlFn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)vtbl[20];

            string name = ReadBstrProperty(item, getNameFn);
            string fullPath = ReadBstrProperty(item, getPathFn);
            string xml = ReadBstrProperty(item, getXmlFn);

            int stateVal = 0;
            _ = getStateFn(item, &stateVal);

            short enabledVal = 0;
            _ = getEnabledFn(item, &enabledVal);

            double lastRunOa = 0;
            int hrLast = getLastRunFn(item, &lastRunOa);

            int lastResult = 0;
            _ = getLastResultFn(item, &lastResult);

            int missed = 0;
            _ = getMissedFn(item, &missed);

            double nextRunOa = 0;
            int hrNext = getNextRunFn(item, &nextRunOa);

            DateTimeOffset? lastRun = ConvertOaDate(hrLast, lastRunOa);
            DateTimeOffset? nextRun = ConvertOaDate(hrNext, nextRunOa);
            (string? managedId, string? managedHash, string? cmdPath) = TaskXmlBuilder.ExtractMetadataFromXml(xml);

            return new RegisteredTaskSnapshot(
                name,
                fullPath,
                Enum.IsDefined((ScheduledTaskState)stateVal) ? (ScheduledTaskState)stateVal : ScheduledTaskState.Unknown,
                enabledVal != 0,
                lastRun,
                nextRun,
                lastResult,
                missed,
                xml,
                managedId,
                managedHash,
                cmdPath);
        }

        private static string ReadBstrProperty(IntPtr obj, delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int> getter)
        {
            IntPtr bstr = IntPtr.Zero;
            int hr = getter(obj, &bstr);
            if (hr < 0 || bstr == IntPtr.Zero)
            {
                return string.Empty;
            }

            try
            {
                return Marshal.PtrToStringBSTR(bstr);
            }
            finally
            {
                Marshal.FreeBSTR(bstr);
            }
        }

        private static DateTimeOffset? ConvertOaDate(int hr, double oaDate)
        {
            if (hr < 0 || oaDate <= 1.0)
            {
                return null;
            }

            try
            {
                DateTime dt = DateTime.FromOADate(oaDate);
                // Windows Task Scheduler returns 1899-12-30 or 1999-11-30 when a task has never run
                if (dt.Year < 2001)
                {
                    return null;
                }

                return new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Local));
            }
            catch
            {
                return null;
            }
        }

        private static string NormalizeFolderPath(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return @"\BootAssistant";
            }

            string trimmed = folderPath.Trim().Replace('/', '\\');
            if (!trimmed.StartsWith('\\'))
            {
                trimmed = "\\" + trimmed;
            }

            return trimmed.Length > 1 ? trimmed.TrimEnd('\\') : trimmed;
        }

        public void Dispose()
        {
            ReleaseComPtr(ref _taskService);
            if (_shouldUninit)
            {
                CoUninitialize();
            }
        }

        private static void ReleaseComPtr(ref IntPtr ptr)
        {
            if (ptr != IntPtr.Zero)
            {
                void** vtbl = *(void***)ptr;
                var releaseFn = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2];
                releaseFn(ptr);
                ptr = IntPtr.Zero;
            }
        }
    }
}
