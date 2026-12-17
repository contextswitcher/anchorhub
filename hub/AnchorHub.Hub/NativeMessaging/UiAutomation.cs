using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AnchorHub.Hub.NativeMessaging;

// The few calls of UI Automation's COM interface that ankd needs. The managed wrapper would pull
// the whole Windows desktop runtime into the exe. The order of the methods is that of
// UIAutomationClient.h: the _n members only fill the slots before the ones used.
[SupportedOSPlatform("windows")]
internal static class UiAutomation
{
    public const int BoundingRectangle = 30001, Name = 30005, ClassName = 30012, IsOffscreen = 30022;
    public const int Descendants = 4;

    public static IUIAutomation Create() =>
        (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"), true)!)!;

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomation
    {
        void _1(); void _2(); void _3();
        IUIAutomationElement ElementFromHandle(IntPtr hwnd);
        void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13();
        void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20();
        IUIAutomationCondition CreatePropertyCondition(int propertyId, [MarshalAs(UnmanagedType.Struct)] object value);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationElement
    {
        void _1(); void _2();
        IUIAutomationElement? FindFirst(int scope, IUIAutomationCondition condition);
        IUIAutomationElementArray? FindAll(int scope, IUIAutomationCondition condition);
        void _5(); void _6(); void _7();
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValue(int propertyId);
    }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationElementArray
    {
        int GetLength();
        IUIAutomationElement GetElement(int index);
    }

    [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationCondition
    {
    }
}
