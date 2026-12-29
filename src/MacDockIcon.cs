#if !BROWSER
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;

namespace NuGetDesktop;

// AppKit owns the running app's Dock image independently of Window.Icon.
internal static class MacDockIcon
{
    const string ObjC = "/usr/lib/libobjc.A.dylib";
    const string Core = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    internal static void Set(Bitmap bitmap)
    {
        using var png = new MemoryStream();
        bitmap.Save(png, new PngBitmapEncoderOptions());
        var data = CFDataCreate(0, png.GetBuffer(), (nint)png.Length);
        if (data == 0) return;
        try
        {
            var image = Send(Send(objc_getClass("NSImage"), sel_registerName("alloc")),
                sel_registerName("initWithData:"), data);
            if (image == 0) return;
            try
            {
                var app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
                SetImage(app, sel_registerName("setApplicationIconImage:"), image);
            }
            finally { Release(image, sel_registerName("release")); }
        }
        finally { CFRelease(data); }
    }

    [DllImport(Core)] static extern nint CFDataCreate(nint allocator, byte[] bytes, nint length);
    [DllImport(Core)] static extern void CFRelease(nint data);
    [DllImport(ObjC)] static extern nint objc_getClass(string name);
    [DllImport(ObjC)] static extern nint sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern nint Send(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern nint Send(nint receiver, nint selector, nint argument);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void SetImage(nint receiver, nint selector, nint image);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void Release(nint receiver, nint selector);
}
#endif
