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
internal enum State { Ready, Started, Unknown, Replaced, WrongFile, Redirected, NoAccess, Temp, Space, Waiting, Failed, Busy }

internal enum Failure { None, Path, Access, Integrity, Redirect, Clr, Start, Process }

internal sealed class Finding
{
    internal State Status { get; }
    internal string Version { get; }
    internal int? Exit { get; }
    internal bool Good=>Status==State.Ready;
    internal Failure Reason { get; }
    internal Finding(State state,string version="",int? exit=null,Failure reason=Failure.None)
    {
        Status=state;Version=version;Exit=exit;Reason=reason;
    }
    internal string Code=>Exit is int value?"0x"+value.ToString("X8",CultureInfo.InvariantCulture):"";
    internal string Description=>Status switch
    {
        State.Ready=>"Самопроверка пройдена. Можно открыть программу с теми же временными параметрами.",
        State.Started=>"Команда запуска передана. Проверьте, открылось ли главное окно.",
        State.WrongFile=>"Откройте распакованную папку и выберите именно CarrierPrism.exe.",
        State.Unknown=>"Контрольная сумма EXE отличается от известных выпусков. Этот файл не запущен. Для новой версии используйте проверку из того же выпуска.",
        State.Replaced=>"После проверки выбрана другая версия. Для её запуска сначала проверьте файл ещё раз.",
        State.Redirected=>"Выберите обычную локальную папку без ссылок и перенаправлений.",
        State.NoAccess=>"Не удалось прочитать файл. Распакуйте весь ZIP в доступную для записи локальную папку.",
        State.Temp=>"Не удалось подготовить локальную временную папку. Проверьте доступ и длину пути к профилю Windows.",
        State.Space=>"Недостаточно места для распаковки компонентов. Освободите место на системном диске и повторите проверку.",
        State.Waiting=>"За 90 секунд проверка не завершилась. Дождитесь закрытия процесса перед повторной попыткой.",
        State.Busy=>"Проверяем файл и запускаем автономную самопроверку. Если окно не отвечает, его можно закрыть.",
        State.Failed when Code=="0x80131506"=>"Среда .NET завершила работу до окончания проверки. По этому коду нельзя определить причину. Скопируйте сводку и укажите, появлялось ли окно.",
        State.Failed when Reason==Failure.Clr=>"Встроенный модуль завершился с кодом 0x80131506. Сохраните Data и проверьте свежую копию программы в новой папке.",
        State.Failed when Reason==Failure.Access=>"Не удаётся открыть файлы в папке программы. Проверьте права на запись и распакуйте ZIP в доступную локальную папку.",
        State.Failed when Reason==Failure.Integrity=>"Проверка встроенных файлов или папки Data не пройдена. Распакуйте весь ZIP в новую папку. Сохраните прежнюю Data отдельно.",
        State.Failed when Reason==Failure.Redirect=>"Часть пути к Data перенаправлена. Распакуйте ZIP в обычную локальную папку без ссылок.",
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
                "Windows x64 · сборка "+Environment.OSVersion.Version.Build.ToString(CultureInfo.InvariantCulture),
                "SSE4.2 по данным Windows · "+Probe.Sse42};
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

    internal static string Sse42=>Environment.OSVersion.Version.Build<19041?"нет сведений":
        IsProcessorFeaturePresent(38)?"доступен":"не подтверждён";

    // Match verified public binaries, not file properties supplied by the
    // selected application. A newer unknown executable is never run.
    static readonly Dictionary<string,string> Versions=new(StringComparer.Ordinal)
    {
        ["675b4a8bf0563e01fc8c1947f0a1413a583b8b33987c87cf4818b1a84711235d"]="8.6.4",
        ["c066c56d3ea62a5a50107a4b4be5b1f91a0bd8eb13018a461319ab15111d2767"]="8.6.5",
        ["81cab9a01b150743ad44d8fb48d5e19f6464b99153574d362b294580db97cc22"]="8.7.0",
        ["72ed0238139ce3fe1adf5b5beca74585b170ae13957b3429ac845828925806cf"]="8.8.0",
        [Pinned.Hash]=Pinned.Version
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
    internal static ProcessStartInfo Options(string exe,string scratch,bool test,bool offline,bool software=false)
    {
        string args=test?"--self-test":offline?"--no-device-window":"";
        if(software&&!test)args=offline?"--no-device-window --software":"--software";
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
        if(test)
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
    internal static Finding Run(string path,bool test=true,bool offline=true,bool software=false,string expectedVersion=null)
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
            if(binary.Length>320L*1024*1024)return new(State.Unknown);
            using var digest=SHA256.Create();
            string hash=BitConverter.ToString(digest.ComputeHash(binary)).Replace("-","").ToLowerInvariant();
            if(!Versions.TryGetValue(hash,out label))return new(State.Unknown);
            if(!test&&(string.IsNullOrEmpty(expectedVersion)||label!=expectedVersion))return new(State.Replaced,label);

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

            using var process=StartWithScratch(Options(app.FullName,scratch,test,offline,software&&SupportsSoftware(label)),scratch);
            if(process==null)return new(State.Failed,label);
            if(!test)
            {
                // A successfully created process can still fail before it
                // displays its first window. Do not retry or terminate it.
                if(process.WaitForExit(2600)&&process.ExitCode!=0)
                    return new(State.Failed,label,process.ExitCode,Failure.Process);
                return new(State.Started,label);
            }
            var detail=ReadError(process.StandardError);
            if(!process.WaitForExit(90000))return new(State.Waiting,label);
            var reason=process.ExitCode==2&&detail.Wait(1000)?detail.Result:Failure.None;
            return new(process.ExitCode==0?State.Ready:State.Failed,label,process.ExitCode,reason);
        }
        catch(Win32Exception error){return new(State.Failed,label,error.NativeErrorCode,Failure.Start);}
        catch(Exception){return new(State.NoAccess,label??"");}
    }
}
