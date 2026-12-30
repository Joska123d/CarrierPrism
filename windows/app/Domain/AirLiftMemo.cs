// Pure presentation component for CarrierPrism. One line per call, no persistence,
// no device API, no identification, no inferred link between old and present slots.
using System;

namespace CarrierSelector;

internal static class AirLiftMemo
{
    internal enum Goal { Understand, AirLiftOnly, EarlierPackage }
    internal enum Device { Unknown, Phone, Tablet }
    internal enum Access { NoRead, Disabled, TrustPaused, Busy, Fresh, Rechecked }
    internal enum Scope { None, ThisLine, OtherLine, Unattributed }
    internal enum Method { Unknown, System, Ipcc, AirLift, Configuration, Package, Mixed }
    internal enum Past { None, Intent, Step, Recorded, RolledBack, Incomplete, Conflict }
    internal enum ReturnFile { NotChecked, Missing, Unusable, Checked }
    internal enum Adjacent { NoConcern, Pending, Changed }
    // Informational labels for the host. There is deliberately no command to
    // write, select, reset, restore, remove, retry or send anything.
    internal enum Next { Leave, Read, CompareLines, ReviewHistory, InspectFiles, ViewProfiles, ReviewSummary }
    internal enum Tone { Neutral, Caution }
    // PendingHere is for a trusted, unresolved CarrierPrism operation on this
    // line only. A CarrierSIM journal must never be its source.
    internal readonly record struct Facts(
        Goal Goal=Goal.Understand,
        Device Device=Device.Unknown,
        Access Access=Access.NoRead,
        Scope Scope=Scope.None,
        Method Method=Method.Unknown,
        Past Past=Past.None,
        ReturnFile ReturnFile=ReturnFile.NotChecked,
        Adjacent Adjacent=Adjacent.NoConcern,
        bool PendingHere=false);
    internal sealed record Card(string Title,string Evidence,string MethodLimit,string AirLiftLimit,
        string Guidance,string Label,Next Next,Tone Tone);

    internal static Card Explain(Facts f,bool english)
    {
        string L(string ru,string en)=>english?en:ru;
        bool valid=Enum.IsDefined(f.Goal)&&Enum.IsDefined(f.Device)&&Enum.IsDefined(f.Access)&&
            Enum.IsDefined(f.Scope)&&Enum.IsDefined(f.Method)&&Enum.IsDefined(f.Past)&&
            Enum.IsDefined(f.ReturnFile)&&Enum.IsDefined(f.Adjacent);
        bool hasPast=f.Past!=Past.None||f.Method!=Method.Unknown;
        bool conflict=!valid||(f.Scope==Scope.None&&hasPast)||
            (f.Scope==Scope.ThisLine&&(f.Past==Past.Conflict||f.Method==Method.Mixed))||
            (f.Device==Device.Unknown&&f.Access is Access.Fresh or Access.Rechecked);
        bool direct=!conflict&&f.Scope==Scope.ThisLine&&hasPast;
        string evidence=conflict?
            L("Сведения расходятся. Способ назначения не установлен.","The evidence conflicts. The assignment method is unknown."):
            f.Scope switch
            {
                Scope.OtherLine=>L("Эта запись относится к другой линии.","This record concerns a different line."),
                Scope.Unattributed=>L("Неясно, к какой SIM относится запись.","The record cannot be linked to a specific SIM."),
                Scope.ThisLine when hasPast=>f.Past switch
                {
                    Past.Intent=>L("Есть план. Удалось ли его выполнить, неизвестно.","A plan exists. Execution is unknown."),
                    Past.Step=>L("Известен один этап. Общий результат неизвестен.","One stage is known. The overall result is unknown."),
                    Past.Recorded=>L("Результат записан в прошлом. Сейчас он может отличаться.","The recorded result is historical and may have changed."),
                    Past.RolledBack=>L("Отмечен откат. Пакеты в записи относятся к попытке до него.","Rollback was recorded. Packages refer to the earlier attempt."),
                    Past.Incomplete=>L("В старой записи нет итога. Она не доказывает сбой сейчас.","The old record lacks an outcome. It does not show a current failure."),
                    _=>L("Есть сведения о способе. Результат неизвестен.","The method was reported. Its outcome is unknown.")
                },
                _=>L("Истории нет. Способ назначения неизвестен.","No history is available. The assignment method is unknown.")
            };
        string method=direct?f.Method switch
        {
            Method.System=>L("Системный выбор профиля не исключает старого правила.",
                "Automatic profile selection does not rule out an older assignment."),
            Method.Ipcc=>L("IPCC меняет назначение пакета. Старое правило может проявиться снова.",
                "IPCC affects package selection. An older assignment may reappear."),
            Method.AirLift=>L("Упоминание AirLift в прошлом не показывает, действует ли правило сейчас.",
                "A past reference to AirLift cannot establish whether the rule is still active."),
            Method.Configuration=>L("Профиль .mobileconfig управляет отдельными настройками. Не удаляйте его для проверки.",
                "A .mobileconfig profile controls separate settings. Do not remove it for testing."),
            Method.Package=>L("Возврат пакета относится к его сохранённой версии.",
                "Package rollback concerns the saved version of that package."),
            _=>L("По имени пакета нельзя узнать, какая программа его назначила.",
                "A package name cannot identify the app that assigned it.")
        }:L("По имени пакета нельзя определить способ назначения.",
            "A package name cannot establish the assignment method.");
        string limit=L("Удаление AirLift не подтверждено. Сброс IPCC сам по себе этого не доказывает.",
            "AirLift removal is unconfirmed. An IPCC reset alone is not evidence of removal.");
        if(f.Device==Device.Tablet)limit+=" "+L("На iPad здесь доступна только сверка.",
            "This iPad view is for comparison only.");
        string pending=L("Исход операции на этой линии неизвестен.","The outcome on this line is unknown.");
        string side=L("Вне плана изменилась другая линия.","The other line changed outside the plan.");
        bool local=f.PendingHere;
        bool changed=f.Adjacent==Adjacent.Changed;
        bool warning=conflict||local||changed||f.Goal==Goal.AirLiftOnly||
            f.Scope==Scope.Unattributed||(direct&&f.Past is Past.Incomplete or Past.RolledBack)||
            (f.Goal==Goal.EarlierPackage&&f.ReturnFile is ReturnFile.Missing or ReturnFile.Unusable);
        Card Show(Next next,string reason)
        {
            string title=local?pending:changed?side:conflict?
                L("Нужна сверка","Check the evidence"):
                L("Что известно об этой линии","What is known about this line");
            string detail=changed&&local?side+" "+evidence:evidence;
            string label=next switch
            {
                Next.Read=>L("Прочитать по USB","Read over USB"),
                Next.CompareLines=>L("Сверить обе линии","Compare both lines"),
                Next.ReviewHistory=>L("Посмотреть историю","Review history"),
                Next.InspectFiles=>L("Проверить файлы возврата","Check rollback files"),
                Next.ViewProfiles=>L("Посмотреть профили","View profiles"),
                Next.ReviewSummary=>L("Посмотреть сводку","Preview summary"),
                _=>L("Оставить как есть","Leave unchanged")
            };
            return new(title,detail,method,limit,reason,label,next,warning?Tone.Caution:Tone.Neutral);
        }
        if(!valid)return Show(Next.Leave,L("Часть данных не распознана. Не меняйте настройки.",
            "Some information is unrecognized. Leave settings unchanged."));
        if(f.Access==Access.Busy)return Show(Next.Leave,L("Дождитесь окончания операции. Не повторяйте запрос.",
            "Wait for the operation to finish. Do not retry."));
        if(f.Access==Access.TrustPaused)return Show(Next.Leave,L("Связь по USB приостановлена. Не повторяйте действие.",
            "USB communication is paused. Do not retry."));
        if(f.Access==Access.Disabled)return Show(Next.Leave,L("USB отключён в программе. Доступна только локальная информация.",
            "USB is disabled in the app. Only local information is available."));
        if(local||changed)
        {
            if(f.Access==Access.Rechecked)
                return Show(Next.ReviewSummary,L("После повторного чтения остаются вопросы. Проверьте сводку обеих линий. Не повторяйте операцию.",
                    "Questions remain after rereading. Review both lines in the summary. Do not repeat the operation."));
            return Show(Next.Read,L("Сначала обновите сведения по USB. Не повторяйте операцию.",
                "Refresh the USB reading first. Do not repeat the operation."));
        }
        if(conflict)return Show(Next.Leave,L("Сохраните исходные файлы. Не меняйте настройки по этой записи.",
            "Keep the original files. Do not change settings based on this record."));
        if(f.Goal==Goal.AirLiftOnly)return Show(Next.Leave,L("Для этой цели подтверждённого способа нет. Не удаляйте eSIM и не сбрасывайте сеть.",
            "There is no verified method for this goal. Keep the eSIM and network settings intact."));
        if(f.Access==Access.NoRead)return Show(Next.Read,L("Прочитайте активные профили. Это не меняет устройство.",
            "Read the active profiles. This leaves the device unchanged."));
        if(f.Scope==Scope.Unattributed)return Show(Next.CompareLines,L("Сверьте обе строки вручную. Номера слотов могли поменяться.",
            "Compare both rows manually. Slots may have changed."));
        if(f.Device==Device.Tablet)return Show(Next.ViewProfiles,L("Сравните доступные настройки мобильных данных.",
            "Compare available cellular data settings."));
        if(f.Goal==Goal.EarlierPackage)
        {
            if(f.ReturnFile==ReturnFile.Missing||f.ReturnFile==ReturnFile.Unusable)
                return Show(Next.Leave,f.ReturnFile==ReturnFile.Missing?
                    L("Сохранённого пакета нет. Снимок не заменяет пакет для возврата.",
                        "No saved package is available. A snapshot cannot replace a rollback package."):
                    L("Файлы возврата не прошли проверку. Не используйте их.",
                        "The rollback files failed validation. Do not use them."));
            if(f.ReturnFile==ReturnFile.Checked)
                return Show(Next.ViewProfiles,L("Сравните сохранённую версию с активной. Проверка файлов не запускает возврат.",
                    "Compare the saved version with the active one. File checks do not start a rollback."));
            return Show(Next.InspectFiles,L("Проверьте наличие, целостность и принадлежность сохранённого пакета.",
                "Check the saved package, its integrity and which line it belongs to."));
        }
        if(direct&&f.Method==Method.Configuration)
            return Show(Next.Leave,L("На устройстве можно посмотреть раздел «VPN и управление устройством».",
                "You can inspect VPN & Device Management on the device."));
        if(direct&&f.Past is Past.Intent or Past.Step or Past.Incomplete or Past.RolledBack)
            return Show(Next.ReviewHistory,L("Проверьте дату и источник сведений. Не повторяйте действие по старой записи.",
                "Check the date and source. Do not repeat an action based on an old record."));
        return Show(Next.ViewProfiles,L("Сравните настройки пакетов. Работа услуг проверяется отдельно.",
            "Compare package settings. Check the actual services separately."));
    }
}
