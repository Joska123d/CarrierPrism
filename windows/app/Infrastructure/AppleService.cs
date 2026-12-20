using System.ComponentModel;
using System.ServiceProcess;

namespace CarrierSelector;

// One read-only local SCM query. No executable paths, serials, process IDs,
// service start rights, elevation, downloads or connection to an iOS device.
internal static class AppleService
{
    internal enum State { Unknown, Missing, Stopped, Starting, Stopping, Running, Paused }
    const int DoesNotExist=1060;
    const string ServiceName="Apple Mobile Device Service";

    internal static State Decode(uint state)=>state switch
    {
        1=>State.Stopped,2 or 5=>State.Starting,3=>State.Stopping,
        4=>State.Running,6 or 7=>State.Paused,_=>State.Unknown
    };

    static State Read()
    {
        try
        {
            using var service=new ServiceController(ServiceName);
            return Decode((uint)service.Status);
        }
        catch(InvalidOperationException failure) when(failure.InnerException is Win32Exception {NativeErrorCode:DoesNotExist})
        {return State.Missing;}
        catch(Win32Exception failure) when(failure.NativeErrorCode==DoesNotExist)
        {return State.Missing;}
        catch(Exception){return State.Unknown;}
    }

    static readonly object Gate=new();
    static Task<State>? outstanding;
    public static async Task<State> Check()
    {
        Task<State> work;
        lock(Gate)
        {
            if(outstanding is not {IsCompleted:false})outstanding=Task.Run(Read);
            work=outstanding;
        }
        try{return await work.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);}
        catch(Exception){return State.Unknown;}
    }

    internal static (string Title,string Detail) Explain(State state)=>state switch
    {
        State.Running=>("Запущена","Если устройство не появилось, проверьте доверие к компьютеру. Попробуйте другой USB-порт или кабель с передачей данных."),
        State.Stopped=>("Остановлена","Закройте iTunes, отключите устройство и откройте инструкцию Apple для службы AMDS. После запуска службы подключите устройство снова."),
        State.Paused=>("Приостановлена","Проверьте состояние службы в Windows. Для iTunes ниже приведена инструкция Apple по перезапуску."),
        State.Missing=>("Не найдена","Проверьте, распознаёт ли устройство приложение «Устройства Apple» или iTunes. В разных комплектах драйверов состав служб может отличаться."),
        State.Starting=>("Запускается","Подождите несколько секунд и повторите проверку службы."),
        State.Stopping=>("Останавливается","Подождите несколько секунд и повторите проверку службы."),
        _=>("Статус недоступен","Windows не вернула состояние службы. Проверьте, видно ли устройство в приложении «Устройства Apple» или iTunes.")
    };
}
