using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StreamDak.Platform.Windows;

/// <summary>
/// Référence vers un objet WinRT, appelé par le rang de ses méthodes. La référence est comptée (<see cref="SafeHandle"/>) : <c>Release</c> n'a lieu qu'une
/// fois, quand plus aucun appel ne s'en sert, même en cas d'erreur, d'oubli ou de libération pendant un appel. Un code d'échec (HRESULT) lève
/// <see cref="InvalidOperationException"/> avec ce code (texte pour le journal : l'intégration affiche le sien). À n'utiliser qu'avec des objets agiles (utilisables depuis tout thread), comme ceux des sessions média.
/// </summary>
internal sealed unsafe class WinRtObject : SafeHandleZeroOrMinusOneIsInvalid
{
    WinRtObject(IntPtr value) : base(true) => SetHandle(value);

    protected override bool ReleaseHandle() { Marshal.Release(handle); return true; }

    /// <summary>Fabrique d'une classe WinRT ; échoue si Windows ne l'a pas (édition sans composants média).</summary>
    public static WinRtObject Factory(string className, Guid iid)
    {
        Check(WindowsCreateString(className, className.Length, out var name));
        try
        {
            Check(RoGetActivationFactory(name, in iid, out var factory));
            return new WinRtObject(factory);
        }
        finally { _ = WindowsDeleteString(name); }
    }

    /// <summary>Autre interface du même objet.</summary>
    public WinRtObject Query(Guid iid)
    {
        bool held = false;
        try
        {
            DangerousAddRef(ref held);
            Check(Marshal.QueryInterface(handle, in iid, out var value));
            return new WinRtObject(value);
        }
        finally { if (held) DangerousRelease(); }
    }

    /// <summary>Méthode sans argument dont l'échec est sans conséquence.</summary>
    public void TryCall(int slot)
    {
        bool held = false;
        try
        {
            DangerousAddRef(ref held);
            _ = ((delegate* unmanaged[Stdcall]<IntPtr, int>)(*(void***)handle)[slot])(handle);
        }
        finally { if (held) DangerousRelease(); }
    }

    /// <summary>Objet renvoyé par une méthode, ou null.</summary>
    public WinRtObject? OptionalObject(int slot)
    {
        IntPtr value = IntPtr.Zero;
        Get(slot, &value);
        return value == IntPtr.Zero ? null : new WinRtObject(value);
    }

    /// <summary>Objet renvoyé par une méthode.</summary>
    public WinRtObject Object(int slot) => OptionalObject(slot) ?? throw new InvalidOperationException("WinRT : objet nul");

    /// <summary>Entier (ou énumération) renvoyé par une méthode.</summary>
    public int Int(int slot)
    {
        int value = 0;
        Get(slot, &value);
        return value;
    }

    /// <summary>Booléen WinRT (un octet) renvoyé par une méthode.</summary>
    public bool Bool(int slot)
    {
        byte value = 0;
        Get(slot, &value);
        return value != 0;
    }

    /// <summary>Texte renvoyé par une méthode (une HSTRING nulle est une chaîne vide).</summary>
    public string Text(int slot)
    {
        IntPtr value = IntPtr.Zero;
        Get(slot, &value);
        if (value == IntPtr.Zero) return "";
        try
        {
            var characters = WindowsGetStringRawBuffer(value, out uint length);
            return new string(characters, 0, (int)length);
        }
        finally { _ = WindowsDeleteString(value); }
    }

    // Toutes les méthodes utilisées ont la même forme : HRESULT Methode([out] T* resultat)
    void Get(int slot, void* result)
    {
        bool held = false;
        try
        {
            DangerousAddRef(ref held);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, void*, int>)(*(void***)handle)[slot])(handle, result));
        }
        finally { if (held) DangerousRelease(); }
    }

    static void Check(int hr)
    {
        // IErrorInfo du thread ignoré (-1) : il peut dater d'un autre appel
        if (hr < 0) throw new InvalidOperationException($"WinRT : 0x{hr:X8}", Marshal.GetExceptionForHR(hr, new IntPtr(-1)));
    }

    [DllImport("combase.dll", ExactSpelling = true)]
    static extern int RoGetActivationFactory(IntPtr classId, in Guid iid, out IntPtr factory);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string source, int length, out IntPtr text);

    [DllImport("combase.dll", ExactSpelling = true)]
    static extern int WindowsDeleteString(IntPtr text);

    [DllImport("combase.dll", ExactSpelling = true)]
    static extern char* WindowsGetStringRawBuffer(IntPtr text, out uint length);
}
