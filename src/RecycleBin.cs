namespace DeskIsle;

// The Shell calls PreDeleteItem immediately before deletion. Refuse any operation
// that does not carry TSF_DELETE_RECYCLE_IF_POSSIBLE, even if the caller asked for recycling.
[ComVisible(true), Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileOperationProgressSink
{
    void StartOperations();
    void FinishOperations(int result);
    void PreRenameItem(uint flags, nint item, nint name);
    void PostRenameItem(uint flags, nint item, nint name, int result, nint created);
    void PreMoveItem(uint flags, nint item, nint folder, nint name);
    void PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created);
    void PreCopyItem(uint flags, nint item, nint folder, nint name);
    void PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created);
    [PreserveSig] int PreDeleteItem(uint flags, nint item);
    void PostDeleteItem(uint flags, nint item, int result, nint created);
    void PreNewItem(uint flags, nint folder, nint name);
    void PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint created);
    void UpdateProgress(uint total, uint progress);
    void ResetTimer();
    void PauseTimer();
    void ResumeTimer();
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class RecycleCheck : IFileOperationProgressSink
{
    readonly Target original;
    internal bool Completed { get; private set; }
    internal RecycleCheck(Target file) => original = file;
    public int PreDeleteItem(uint flags, nint item) =>
        (flags & 0x80) != 0 && original.Live ? 0 : unchecked((int)0x800704C7);
    public void PostDeleteItem(uint flags, nint item, int result, nint created)
    {
        Completed = result >= 0 && (flags & 0x80) != 0 && !original.Live;
    }
    public void StartOperations() { }
    public void FinishOperations(int result) { }
    public void PreRenameItem(uint flags, nint item, nint name) { }
    public void PostRenameItem(uint flags, nint item, nint name, int result, nint created) { }
    public void PreMoveItem(uint flags, nint item, nint folder, nint name) { }
    public void PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created) { }
    public void PreCopyItem(uint flags, nint item, nint folder, nint name) { }
    public void PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created) { }
    public void PreNewItem(uint flags, nint folder, nint name) { }
    public void PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint created) { }
    public void UpdateProgress(uint total, uint progress) { }
    public void ResetTimer() { }
    public void PauseTimer() { }
    public void ResumeTimer() { }
}

static class RecycleBin
{
    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(); void Unadvise();
        void SetOperationFlags(uint flags);
        void SetProgressMessage(); void SetProgressDialog(); void SetProperties();
        void SetOwnerWindow(nint owner);
        void ApplyPropertiesToItem(); void ApplyPropertiesToItems(); void RenameItem(); void RenameItems();
        void MoveItem(); void MoveItems(); void CopyItem(); void CopyItems();
        void DeleteItem(nint item, [MarshalAs(UnmanagedType.Interface)] IFileOperationProgressSink check);
        void DeleteItems(); void NewItem(); void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, nint context, ref Guid iid, out nint item);

    public static bool Send(Target file, nint owner)
    {
        if (!file.Live || Path.GetDirectoryName(file.Path) == null ||
            new DriveInfo(Path.GetPathRoot(file.Path)!).DriveType != DriveType.Fixed) return false;
        Guid iid = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
        var operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new("3AD05575-8857-4850-9277-11B85BDB8E09"), true)!)!;
        nint item = 0;
        try
        {
            SHCreateItemFromParsingName(file.Path, 0, ref iid, out item);
            var check = new RecycleCheck(file);
            const uint recycle = 0x80000, addUndo = 0x20000000, warnPermanent = 0x4000, confirmed = 0x10;
            operation.SetOperationFlags(recycle | addUndo | warnPermanent | confirmed);
            operation.SetOwnerWindow(owner);
            operation.DeleteItem(item, check);
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);
            return !aborted && check.Completed;
        }
        finally
        {
            if (item != 0) Marshal.Release(item);
            Marshal.ReleaseComObject(operation);
        }
    }
}
