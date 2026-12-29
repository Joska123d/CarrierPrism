#if QA
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace CarrierSelector;

// Test a paste target separate from the WPF sender. No clipboard calls.
// TOM Paste falls back to the real clipboard for an invalid variant. Validate
// VT_UNKNOWN and query the data object before handing the variant to Rich Edit.
internal static class UnicodePaste
{
    const int CfUnicodeText=13, EmGetOleInterface=0x043C, EmExLimitText=0x0435;
    const ushort Unknown=13;
    [StructLayout(LayoutKind.Explicit,Size=24)]
    struct Source
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Object;
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint CreateWindowExW(uint ex,string name,string caption,uint style,int x,int y,int width,int height,
        nint parent,nint menu,nint instance,nint arg);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd,uint msg,nint arg,out nint value);
    [DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd,uint msg,nint arg,nint value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetWindowTextW(nint hwnd,StringBuilder dest,int size);

    // ITextDocument::Range and ITextRange::Paste, Windows SDK TOM.h.
    delegate int Range(nint document,int start,int end,out nint range);
    delegate int Paste(nint range,ref Source input,int format);
    static T Method<T>(nint ptr,int slot) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(ptr),slot*IntPtr.Size));

    static void Check(int hr,string step)=>Lab.Require(hr==0,$"native Unicode paste, {step} {hr:X8}");

    internal static void Verify(DataObject data,string expected,bool paragraphFixture)
    {
        Lab.Require(IntPtr.Size==8&&expected.Length is >0 and <200000,"bounded x64 paste");
        var dll=NativeLibrary.Load(System.IO.Path.Combine(Environment.SystemDirectory,"msftedit.dll"));
        nint hwnd=0,ole=0,document=0,range=0,source=0,confirm=0;
        try
        {
            hwnd=CreateWindowExW(0,"RICHEDIT50W","",0x80000004,0,0,320,120,0,0,0,0); // hidden WS_POPUP | ES_MULTILINE
            Lab.Require(hwnd!=0,"private native paste target");
            SendMessageW(hwnd,EmExLimitText,0,500000);
            Lab.Require(SendMessageW(hwnd,EmGetOleInterface,0,out ole)!=0&&ole!=0,"Rich Edit OLE");
            var tom=new Guid("8CC497C0-A1DF-11CE-8098-00AA0047BE5D");
            Check(Marshal.QueryInterface(ole,in tom,out document),"ITextDocument");
            Check(Method<Range>(document,24)(document,0,0,out range),"Range");
            source=Marshal.GetIUnknownForObject(data);
            var iid=typeof(System.Runtime.InteropServices.ComTypes.IDataObject).GUID;
            Check(Marshal.QueryInterface(source,in iid,out confirm),"IDataObject");
            var input=new Source{Type=Unknown,Object=source};
            Lab.Require(input.Type==(ushort)VarEnum.VT_UNKNOWN&&input.Object!=0&&confirm!=0,"explicit private data object");
            Check(Method<Paste>(range,50)(range,ref input,CfUnicodeText),"Paste");
            var result=new StringBuilder(2*expected.Length+8);
            int length=GetWindowTextW(hwnd,result,result.Capacity);
            var a=result.ToString().ReplaceLineEndings("\n");
            var b=expected.ReplaceLineEndings("\n");
            var match=Enumerable.Range(0,Math.Min(a.Length,b.Length)).TakeWhile(i=>a[i]==b[i]).Count();
            // The final CRLF of an artificial paragraph can become Rich Edit's
            // implicit end-of-document mark. No such allowance for real reports.
            var implicitParagraph=paragraphFixture&&expected.EndsWith("\r\n",StringComparison.Ordinal)
                &&a==b[..^1];
            Lab.Require(length>0&&length<result.Capacity-1&&(a==b||implicitParagraph),
                $"native Rich Edit received the entire preview, including non-BMP characters (read {length}, normalized {a.Length} of {b.Length}, prefix {match}, implicit paragraph {implicitParagraph})");
        }
        finally
        {
            foreach(var ptr in new[]{confirm,source,range,document,ole})if(ptr!=0)Marshal.Release(ptr);
            if(hwnd!=0)DestroyWindow(hwnd);
            NativeLibrary.Free(dll);
            GC.KeepAlive(data);
        }
    }
}
#endif
