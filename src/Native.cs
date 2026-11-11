using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PackVice
{
    internal static class MsiNative
    {
        public const int ERROR_SUCCESS = 0;
        public const int ERROR_MORE_DATA = 234;
        public const int ERROR_NO_MORE_ITEMS = 259;
        public const int MSI_NULL_INTEGER = unchecked((int)0x80000000);

        public const int MSIDBOPEN_READONLY = 0;
        public const int MSIDBOPEN_TRANSACT = 1;
        public const int MSIDBOPEN_DIRECT = 2;
        public const int MSIDBOPEN_CREATE = 3;

        public const int MSICOLINFO_NAMES = 0;
        public const int MSICOLINFO_TYPES = 1;

        public const int MSIMODIFY_INSERT = 1;
        public const int MSIMODIFY_UPDATE = 2;
        public const int MSIMODIFY_DELETE = 6;

        public const uint VT_EMPTY = 0;
        public const uint VT_I2 = 2;
        public const uint VT_I4 = 3;
        public const uint VT_LPSTR = 30;
        public const uint VT_FILETIME = 64;

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiOpenDatabaseW")]
        public static extern int MsiOpenDatabase(string path, IntPtr persist, out IntPtr handle);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiDatabaseOpenViewW")]
        public static extern int MsiDatabaseOpenView(IntPtr db, string query, out IntPtr view);

        [DllImport("msi.dll")]
        public static extern int MsiViewExecute(IntPtr view, IntPtr record);

        [DllImport("msi.dll")]
        public static extern int MsiViewFetch(IntPtr view, out IntPtr record);

        [DllImport("msi.dll")]
        public static extern int MsiViewClose(IntPtr view);

        [DllImport("msi.dll")]
        public static extern int MsiViewModify(IntPtr view, int mode, IntPtr record);

        [DllImport("msi.dll")]
        public static extern int MsiViewGetColumnInfo(IntPtr view, int info, out IntPtr record);

        [DllImport("msi.dll")]
        public static extern int MsiDatabaseCommit(IntPtr db);

        [DllImport("msi.dll")]
        public static extern int MsiCloseHandle(IntPtr handle);

        [DllImport("msi.dll")]
        public static extern IntPtr MsiCreateRecord(uint count);

        [DllImport("msi.dll")]
        public static extern uint MsiRecordGetFieldCount(IntPtr record);

        [DllImport("msi.dll")]
        public static extern bool MsiRecordIsNull(IntPtr record, uint field);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiRecordGetStringW")]
        public static extern int MsiRecordGetString(IntPtr record, uint field, StringBuilder value, ref uint size);

        [DllImport("msi.dll")]
        public static extern int MsiRecordGetInteger(IntPtr record, uint field);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiRecordSetStringW")]
        public static extern int MsiRecordSetString(IntPtr record, uint field, string value);

        [DllImport("msi.dll")]
        public static extern int MsiRecordSetInteger(IntPtr record, uint field, int value);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiRecordSetStreamW")]
        public static extern int MsiRecordSetStream(IntPtr record, uint field, string path);

        [DllImport("msi.dll")]
        public static extern int MsiRecordReadStream(IntPtr record, uint field, byte[] buffer, ref uint size);

        [DllImport("msi.dll")]
        public static extern uint MsiRecordDataSize(IntPtr record, uint field);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiDatabaseGetPrimaryKeysW")]
        public static extern int MsiDatabaseGetPrimaryKeys(IntPtr db, string table, out IntPtr record);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiDatabaseExportW")]
        public static extern int MsiDatabaseExport(IntPtr db, string table, string folder, string file);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiDatabaseImportW")]
        public static extern int MsiDatabaseImport(IntPtr db, string folder, string file);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiGetSummaryInformationW")]
        public static extern int MsiGetSummaryInformation(IntPtr db, string path, uint updateCount, out IntPtr summary);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiSummaryInfoGetPropertyW")]
        public static extern int MsiSummaryInfoGetProperty(IntPtr summary, uint property, out uint dataType, out int intValue,
            ref System.Runtime.InteropServices.ComTypes.FILETIME time, StringBuilder value, ref uint size);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiSummaryInfoSetPropertyW")]
        public static extern int MsiSummaryInfoSetProperty(IntPtr summary, uint property, uint dataType, int intValue,
            ref System.Runtime.InteropServices.ComTypes.FILETIME time, string value);

        [DllImport("msi.dll")]
        public static extern int MsiSummaryInfoPersist(IntPtr summary);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiDatabaseGenerateTransformW")]
        public static extern int MsiDatabaseGenerateTransform(IntPtr db, IntPtr dbReference, string transformFile, int reserved1, int reserved2);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiCreateTransformSummaryInfoW")]
        public static extern int MsiCreateTransformSummaryInfo(IntPtr db, IntPtr dbReference, string transformFile, int errorConditions, int validation);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiDatabaseApplyTransformW")]
        public static extern int MsiDatabaseApplyTransform(IntPtr db, string transformFile, int errorConditions);

        [DllImport("msi.dll")]
        public static extern IntPtr MsiGetLastErrorRecord();

        [DllImport("msi.dll", CharSet = CharSet.Unicode, EntryPoint = "MsiFormatRecordW")]
        public static extern int MsiFormatRecord(IntPtr install, IntPtr record, StringBuilder result, ref uint size);
    }

    internal static class ResNative
    {
        public const int RT_ICON = 3;
        public const int RT_GROUP_ICON = 14;
        public const int RT_VERSION = 16;
        public const uint LOAD_LIBRARY_AS_DATAFILE = 0x2;
        public const uint LOAD_LIBRARY_AS_IMAGE_RESOURCE = 0x20;

        public delegate bool EnumResNameProc(IntPtr module, IntPtr type, IntPtr name, IntPtr param);
        public delegate bool EnumResLangProc(IntPtr module, IntPtr type, IntPtr name, ushort language, IntPtr param);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr BeginUpdateResource(string fileName, bool deleteExisting);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool UpdateResource(IntPtr update, IntPtr type, IntPtr name, ushort language, byte[] data, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool EndUpdateResource(IntPtr update, bool discard);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);

        [DllImport("kernel32.dll")]
        public static extern bool FreeLibrary(IntPtr module);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool EnumResourceNames(IntPtr module, IntPtr type, EnumResNameProc proc, IntPtr param);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool EnumResourceLanguages(IntPtr module, IntPtr type, IntPtr name, EnumResLangProc proc, IntPtr param);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr FindResourceEx(IntPtr module, IntPtr type, IntPtr name, ushort language);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr LoadResource(IntPtr module, IntPtr resInfo);

        [DllImport("kernel32.dll")]
        public static extern IntPtr LockResource(IntPtr resData);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint SizeofResource(IntPtr module, IntPtr resInfo);
    }
}
