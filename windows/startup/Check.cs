using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace PrismCheck;

// This program runs on the inbox .NET Framework. It stays independent of
// the WPF app's .NET host, portable Data, driver stack and Python adapter.
internal enum State { Ready, Started, Unknown, Replaced, WrongFile, Redirected, NoAccess, Temp, Space, Waiting, Failed, Busy, UnsupportedMode, Locked }

internal enum Failure { None, Path, Access, Integrity, Redirect, Clr, Start, Process, Scratch, Locked, Space }

internal sealed class Finding
{
    internal State Status { get; }
    internal string Version { get; }
    internal int? Exit { get; }
    internal bool Good=>Status==State.Ready;
    // Kept only in memory. An executable with the same version but a different
    // digest must pass its own self-test before the launcher can start it.
    internal string VerifiedHash { get; }
    internal Failure Reason { get; }
    readonly bool needsSse42;
    readonly bool? sse42;
    internal Finding(State state,string version="",int? exit=null,Failure reason=Failure.None,
        bool needsSse42=false,bool? sse42=null,string verifiedHash=null)
    {
        Status=state;Version=version;Exit=exit;Reason=reason;
        this.needsSse42=needsSse42;
        this.sse42=sse42;
        VerifiedHash=state==State.Ready?verifiedHash:null;
    }
    internal string Code=>Exit is int value?"0x"+value.ToString("X8",CultureInfo.InvariantCulture):"";
    internal string Description=>Status switch
    {
        State.Ready=>"Самопроверка пройдена. Выберите параметры для одного запуска CarrierPrism.",
        State.Started=>"Команда запуска передана. Проверьте, открылось ли главное окно.",
        State.WrongFile=>"Откройте распакованную папку и выберите именно CarrierPrism.exe.",
        State.Unknown=>"Контрольная сумма EXE отличается от известных выпусков. Этот файл не запущен. Для новой версии используйте проверку из того же выпуска.",
        State.Replaced=>"Файл изменился или ещё не проверен. Нажмите «Проверить» перед запуском.",
        State.UnsupportedMode=>"Эта версия не поддерживает автономный режим. Запуск отменён. Выберите CarrierPrism 8.10.0 или новее.",
        State.Redirected=>"Путь перенаправлен или у файла несколько имён. Выберите распакованную копию в обычной локальной папке без ссылок.",
        State.NoAccess=>"Не удалось прочитать файл. Распакуйте весь ZIP в доступную для записи локальную папку.",
        State.Temp=>"Не удалось подготовить локальную временную папку. Проверьте доступ и длину пути к профилю Windows.",
        State.Space=>"Недостаточно места для распаковки компонентов. Освободите место на системном диске и повторите проверку.",
        State.Waiting=>"За 90 секунд проверка не завершилась. Дождитесь закрытия процесса перед повторной попыткой.",
        State.Busy=>"Проверяем файл и запускаем автономную самопроверку. Если окно не отвечает, его можно закрыть.",
        // These are return codes of the child, never Win32 errors from Start.
        // A missing component cannot be identified from its status alone.
        State.Failed when Reason!=Failure.Start && Code=="0x800080A0" =>
            "При распаковке .NET не удалось прочитать или записать файл. Проверьте место и доступ к временной папке Windows. Сохраните Data.",
        State.Failed when Reason!=Failure.Start && Code=="0x8000809F" =>
            "Не удалось распаковать компоненты из EXE. Проверьте место на диске и попробуйте свежую копию в отдельной папке. Сохраните Data.",
        State.Failed when Reason!=Failure.Start && Code=="0xC0000135" =>
            "Windows не нашла нужную библиотеку. Распакуйте весь архив в новую папку. Если ошибка повторится, посмотрите название библиотеки в журнале «Приложение».",
        State.Failed when Reason!=Failure.Start && Code=="0xC000007B" =>
            "Windows не распознала формат одного из компонентов. Проверьте, что у вас Windows x64, и распакуйте весь архив в новую папку. Сохраните прежнюю Data.",
        State.Failed when Reason!=Failure.Start && Code=="0xC0000142" =>
            "Windows сообщила об ошибке инициализации библиотеки. Откройте журнал «Приложение» и проверьте, указан ли там модуль. Скопируйте сводку без снимка журнала.",
        State.Failed when needsSse42 && sse42==false && Reason!=Failure.Start && Code is "0x80131506" or "0xC000001D" =>
            "Этому выпуску нужна SSE4.2, а Windows не подтвердила её наличие. Попробуйте выпуск с .NET 10 LTS или другой компьютер. Переустанавливать драйверы Apple и .NET не нужно.",
        State.Failed when Code=="0x80131506"=>"Среда .NET завершила работу до окончания проверки. По этому коду нельзя определить причину. Скопируйте сводку и укажите, появлялось ли окно.",
        State.Failed when Code=="0xC000001D" && Reason!=Failure.Start =>
            "Windows сообщила о недопустимой инструкции процессора. Укажите модель процессора и проверьте, доступен ли запуск на другом компьютере. Снимок экрана с данными компьютера не нужен.",
        State.Failed when Reason==Failure.Clr=>"Встроенный модуль завершился с кодом 0x80131506. Сохраните Data и проверьте свежую копию программы в новой папке.",
        State.Failed when Reason==Failure.Space=>"Недостаточно места. Проверьте свободное место на диске с программой и на диске временных файлов Windows. Папку Data сохраните.",
        State.Locked=>"Файл занят. Дождитесь завершения копирования или обновления программы и повторите проверку.",
        State.Failed when Reason==Failure.Locked=>"Файл программы занят. Закройте другие копии CarrierPrism и дождитесь завершения копирования. Затем повторите проверку.",
        State.Failed when Reason==Failure.Scratch=>"Не удалось использовать временную папку. Помощник задаёт TEMP и TMP только на время запуска. Проверьте доступ к локальной папке профиля Windows и длину пути к ней.",
        State.Failed when Reason==Failure.Access=>"Не удаётся открыть файлы. Проверьте права на запись в папке программы и временной папке Windows. Сохраните Data перед переносом.",
        State.Failed when Reason==Failure.Integrity=>"Проверка встроенных файлов или папки Data не пройдена. Распакуйте весь ZIP в новую папку. Сохраните прежнюю Data отдельно.",
        State.Failed when Reason==Failure.Redirect=>"Путь перенаправлен или у файла несколько имён. Распакуйте ZIP в обычную локальную папку без ссылок. Сохраните прежнюю Data отдельно.",
        State.Failed when Reason==Failure.Path=>"Слишком длинный путь. Закройте программу и перенесите распакованную папку вместе с Data ближе к корню диска.",
        State.Failed when Reason==Failure.Start=>"Windows не смогла запустить файл. Проверьте доступ к нему и журнал «Приложение».",
        State.Failed when Reason==Failure.Process=>"Программа завершилась сразу после открытия. Скопируйте сводку и укажите, успело ли появиться окно.",
        State.Failed when Exit==2=>"Проверка встроенного модуля не завершилась. Попробуйте заново распаковать исходный ZIP в пустую папку.",
        State.Failed when Exit==3=>"Проверка не подтвердила доступность всех моделей. Распакуйте полный архив повторно.",
        _=>"Не удалось запустить программу. Проверьте архив и журнал «Приложение» в Windows. Не отключайте защиту."
    };
    internal string Report
    {
        get
        {
            // Fixed vocabulary. No command line, path, username, raw error,
            // process output, device, machine identifier or SIM data.
            var lines=new List<string>{"CarrierPrism · проверка запуска "+Pinned.Version,
                "Windows x64 · сборка "+Environment.OSVersion.Version.Build.ToString(CultureInfo.InvariantCulture)};
            if(needsSse42)
                lines.Add("SSE4.2 для этого выпуска · "+(sse42 is true?"доступна":sse42 is false?"не подтверждена":"нет сведений"));
            if(Version!="")lines.Add("Проверяемый выпуск · "+Version);
            lines.Add("Результат · "+Description);
            if(Code!="")lines.Add((Reason==Failure.Start?"Код Windows":Reason==Failure.Process?"Код программы":"Код самопроверки")+" · "+Code);
            return string.Join(Environment.NewLine,lines);
        }
    }
}

internal static class Probe
{
    [DllImport("kernel32.dll")]
    static extern bool IsProcessorFeaturePresent(uint feature);

    [StructLayout(LayoutKind.Sequential)]
    struct FileInformation
    {
        internal FileAttributes Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
        internal uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }

    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file,out FileInformation info);

    // Reason about the open file, not just the spelling the user selected.
    // An ordinary NTFS hard link does not set the reparse-point attribute.
    static bool SingleName(FileStream file)
    {
        if(!GetFileInformationByHandle(file.SafeFileHandle,out var info))throw new IOException();
        return info.Links==1&&(info.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint))==0;
    }

    // PF_SSE4_2_INSTRUCTIONS_AVAILABLE. An unavailable flag is not conclusive.
    static bool? Sse42=>Environment.OSVersion.Version.Build<19041?null:IsProcessorFeaturePresent(38);

    // Match verified public binaries, not file properties supplied by the
    // selected application. A newer unknown executable is never run.
    static readonly Dictionary<string,(string Version,bool NeedsSse42)> Previous=new(StringComparer.Ordinal)
    {
        ["675b4a8bf0563e01fc8c1947f0a1413a583b8b33987c87cf4818b1a84711235d"]=("8.6.4",true),
        ["c066c56d3ea62a5a50107a4b4be5b1f91a0bd8eb13018a461319ab15111d2767"]=("8.6.5",true),
        ["81cab9a01b150743ad44d8fb48d5e19f6464b99153574d362b294580db97cc22"]=("8.7.0",true),
        ["72ed0238139ce3fe1adf5b5beca74585b170ae13957b3429ac845828925806cf"]=("8.8.0",true),
        ["1649dd7730cd5a3acdac853bdbae82838c3e5751fe4ab9dac73a8fef1cd87bb4"]=("8.9.0",true),
        ["fc740984c6f6d38acf4b33cce150f2dcd38e54be438fa3a8118c320a8ba85f0f"]=("8.9.1",true),
        ["ad19d58e15e21f58b764f088c63067291a72803946a835bdf4163046ab1bf7e5"]=("8.10.0",false),
        ["a1a5e0c435e6dbc91b8a36441ad8993414ab743fa6ed1a6e3e13ae5b59e45c0e"]=("8.11.0",false),
        ["55d12590818a169dc4372137089596c69ad19bef11a48f681a9a6bf0a319bf39"]=("8.12.0",false),
        ["4ef83901beab304837d0313aebe6b7b639eaa091d71da87cecf59e6ebbfbfc06"]=("8.13.0",false),
        ["6975ad263ab3daa981b40cf9a8d32f3a922c174d9f8704676b9df3d1c42166ce"]=("8.13.1",false),
        ["96f436b751505d935005f3c6f236bcdf41d8258ee7bb837a6f55c9a990b7e412"]=("8.14.0",false),
        ["8c6707ab5f7b8baba8616de67445392b2f4c9f26bfdbde2ef79f77f14cb6bfdc"]=("8.14.1",false)
    };

    internal static bool Physical(string folder)
    {
        if(string.IsNullOrEmpty(folder)||folder.Length<3||folder[1]!=':'||folder[2]!='\\'||!char.IsLetter(folder[0]))return false;
        var dir=new DirectoryInfo(folder);
        if(new DriveInfo(dir.Root.FullName).DriveType is not (DriveType.Fixed or DriveType.Removable))return false;
        for(var cur=dir;cur!=null;cur=cur.Parent)
        {
            if(!cur.Exists||(cur.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        }
        return true;
    }

    internal static string Scratch(string local)
    {
        if(!Physical(local))return null;
        string folder=Path.Combine(local,"CarrierPrism","StartCheck");
        // Use the Windows user profile, never a shared global temp folder.
        // Leave headroom for the .NET extraction and Python module paths.
        if(folder.Length>155)return null;
        foreach(string name in new[]{"CarrierPrism","StartCheck"})
        {
            local=Path.Combine(local,name);
            if(!Directory.Exists(local))Directory.CreateDirectory(local);
            if(!Physical(local))return null;
        }
        return folder;
    }

    internal static bool SupportsSoftware(string release)=>Version.TryParse(release,out var version)&&version>=new Version(8,8,0);
    internal static bool SupportsOffline(string release)=>Version.TryParse(release,out var version)&&version>=new Version(8,10,0);
    internal static ProcessStartInfo Options(string exe,string scratch,bool test,bool withoutUsb,bool software=false,bool offline=false)
    {
        string args=test?"--self-test":offline?"--offline":withoutUsb?"--no-device-window":"";
        if(software&&!test)args=args.Length==0?"--software":args+" --software";
        var cmd=new ProcessStartInfo(exe,args)
        {
            UseShellExecute=false,CreateNoWindow=test,RedirectStandardError=test,
            WorkingDirectory=Path.GetDirectoryName(exe),
        };
        // Process-local changes only. Do not edit the registry or the user's
        // settings. No PowerShell or intermediary command interpreter.
        cmd.EnvironmentVariables["TEMP"]=scratch;
        cmd.EnvironmentVariables["TMP"]=scratch;
        cmd.EnvironmentVariables["DOTNET_BUNDLE_EXTRACT_BASE_DIR"]=Path.Combine(scratch,"net");
        // Only the non-interactive check reports host failures here. Keep
        // runtime dialogs intact for the user's subsequent interactive run.
        if(test)cmd.EnvironmentVariables["DOTNET_DISABLE_GUI_ERRORS"]="1";
        if(test||offline)
        {
            cmd.EnvironmentVariables["CARRIER_CDN_OFFLINE"]="1";
            cmd.EnvironmentVariables["USBMUXD_SOCKET_ADDRESS"]="127.0.0.1:0";
        }
        return cmd;
    }

    // Consume stderr while the child runs, even if a runtime failure
    // produces a large diagnostic. Keep only a fixed-size possible code.
    // Nothing from the path, error text or command line enters the report.
    internal static async Task<Failure> ReadError(TextReader reader)
    {
        try
        {
            const int limit=48;
            var input=new char[512];
            var code=new char[limit];
            int pos=0,read;
            while((read=await reader.ReadAsync(input,0,input.Length).ConfigureAwait(false))!=0)
            {
                if(pos<limit&&read<=limit-pos)Array.Copy(input,0,code,pos,read);
                pos=Math.Min(limit+1,pos+read);
            }
            if(pos>limit)return Failure.None;
            return new string(code,0,pos).TrimEnd('\r','\n') switch
            {
                "CarrierPrism/access"=>Failure.Access,
                "CarrierPrism/integrity"=>Failure.Integrity,
                "CarrierPrism/redirect"=>Failure.Redirect,
                "CarrierPrism/path"=>Failure.Path,
                "CarrierPrism/temp-path"=>Failure.Scratch,
                "CarrierPrism/file-busy"=>Failure.Locked,
                "CarrierPrism/space"=>Failure.Space,
                "CarrierPrism/runtime-clr"=>Failure.Clr,
                _=>Failure.None
            };
        }
        catch(Exception){return Failure.None;}
    }

    static readonly object Starting=new();
    static Process StartWithScratch(ProcessStartInfo cmd,string scratch)
    {
        // Windows can consult the *parent* TEMP during CreateProcess, before
        // the child sees its own environment block. Limit both overrides to
        // this utility / this call. Never change user or machine settings.
        lock(Starting)
        {
            string temp=Environment.GetEnvironmentVariable("TEMP");
            string tmp=Environment.GetEnvironmentVariable("TMP");
            try
            {
                Environment.SetEnvironmentVariable("TEMP",scratch,EnvironmentVariableTarget.Process);
                Environment.SetEnvironmentVariable("TMP",scratch,EnvironmentVariableTarget.Process);
                return Process.Start(cmd);
            }
            finally
            {
                Environment.SetEnvironmentVariable("TEMP",temp,EnvironmentVariableTarget.Process);
                Environment.SetEnvironmentVariable("TMP",tmp,EnvironmentVariableTarget.Process);
            }
        }
    }

#if QA
    internal static string TestRoot;
#endif
    internal static Finding Run(string path,bool test=true,bool withoutUsb=true,bool software=false,string expectedHash=null,bool offline=false)
    {
        string label="";
        try
        {
            if(string.IsNullOrWhiteSpace(path)||!string.Equals(Path.GetFileName(path),"CarrierPrism.exe",StringComparison.OrdinalIgnoreCase))
                return new(State.WrongFile);
            if(!Physical(Path.GetDirectoryName(path)))return new(State.Redirected);
            var app=new FileInfo(path);
            if(!app.Exists)return new(State.WrongFile);
            if((app.Attributes&FileAttributes.ReparsePoint)!=0)return new(State.Redirected);
            // Keep the read handle open while starting the exact checked file.
            using var binary=new FileStream(app.FullName,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan);
            if(!SingleName(binary))return new(State.Redirected);
            if(binary.Length>320L*1024*1024)return new(State.Unknown);
            using var digest=SHA256.Create();
            string hash=BitConverter.ToString(digest.ComputeHash(binary)).Replace("-","").ToLowerInvariant();
            bool needsSse42=false;
            if(Previous.TryGetValue(hash,out var previous))
            {
                label=previous.Version;
                needsSse42=previous.NeedsSse42;
            }
            else
            {
                if(hash!=Pinned.Hash)return new(State.Unknown);
                label=Pinned.Version;
            }
            bool? sse42=needsSse42?Sse42:null;
            if(!test&&!string.Equals(hash,expectedHash,StringComparison.Ordinal))return new(State.Replaced,label);
            if(!test&&offline&&!SupportsOffline(label))return new(State.UnsupportedMode,label);

            string scratch;
            try
            {
                var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
#if QA
                if(TestRoot!=null)local=TestRoot;
#endif
                scratch=Scratch(local);
                if(scratch==null)return new(State.Temp,label);
                var volume=new DriveInfo(Path.GetPathRoot(scratch));
                if(volume.AvailableFreeSpace<400L*1024*1024)return new(State.Space,label);
                var net=Path.Combine(scratch,"net");
                if(!Directory.Exists(net))Directory.CreateDirectory(net);
                if(!Physical(net))return new(State.Temp,label);
            }
            catch(Exception){return new(State.Temp,label);}

            if(!SingleName(binary)||!Physical(app.DirectoryName))return new(State.Redirected,label);
            using var process=StartWithScratch(Options(app.FullName,scratch,test,withoutUsb,software&&SupportsSoftware(label),offline),scratch);
            if(process==null)return new(State.Failed,label);
            if(!test)
            {
                // A successfully created process can still fail before it
                // displays its first window. Do not retry or terminate it.
                if(process.WaitForExit(2600)&&process.ExitCode!=0)
                    return new(State.Failed,label,process.ExitCode,Failure.Process,needsSse42,sse42);
                return new(State.Started,label);
            }
            var detail=ReadError(process.StandardError);
            if(!process.WaitForExit(90000))return new(State.Waiting,label);
            var reason=process.ExitCode==2&&detail.Wait(1000)?detail.Result:Failure.None;
            return new(process.ExitCode==0?State.Ready:State.Failed,label,process.ExitCode,reason,needsSse42,sse42,hash);
        }
        // A writer may still be unpacking an otherwise valid ZIP. Do not
        // advise the user to change permissions for a temporary share lock.
        catch(IOException error)when(error.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021))
            {return new(State.Locked,label);}
        catch(Win32Exception error)when(error.NativeErrorCode is 32 or 33){return new(State.Locked,label);}
        catch(Win32Exception error){return new(State.Failed,label,error.NativeErrorCode,Failure.Start);}
        catch(Exception){return new(State.NoAccess,label??"");}
    }
}
