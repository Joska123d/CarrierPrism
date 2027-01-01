using Avalonia;
using Avalonia.Controls;

namespace CarrierPrism;

public sealed partial class MainWindow
{
    int beforeHelp;
    string helpQuery="";
    Control HelpPage()
    {
        (string q,string a)[] answers=[
            (T("Что умеет Cross?","What can Cross do?"),
             T("Это справочник для чтения и сравнения. Посмотри примеры профилей, выбери модель и сборку или открой сохранённый отчёт. Для работы по USB и установки профилей на iPhone или iPad нужна основная версия CarrierPrism для Windows x64.",
               "Cross lets you read and compare profiles. Browse examples, choose a model and build or open a saved record. To use USB or install profiles on an iPhone or iPad, use the full CarrierPrism app for Windows x64.")),
            (T("Как найти свой выпуск iOS или iPadOS?","How do I find my iOS or iPadOS build?"),
             T("Открой «Устройства и ОС». Слева введи модель или номер вида A3523. Справа введи версию или код сборки. В списке есть выпуски без таблицы профилей. Фильтр «Только с профилями» оставит те, для которых она есть. Данные соседней сборки не подставляются.",
               "Open Devices & OS. Search for a model or a number like A3523 on the left. Enter the version or build ID on the right. Some releases have no profile table. Use With profiles only to show available tables. Cross never substitutes another build.")),
            (T("Что означают выпуск, RC и beta?","What is a release, RC or beta?"),
             T("Выпуск — общедоступная версия системы. RC (Release Candidate) — кандидат на выпуск. Beta — версия для испытаний. У двух вариантов одной beta могут различаться коды, например iOS 27.4 beta 1 (24D5036h) и iOS 27.4 beta 1 (24D5036l). Сверяй код в скобках.",
               "A public release is available to regular users. RC stands for Release Candidate. A beta is a test version. Two builds of the same beta may have separate IDs, such as iOS 27.4 beta 1 (24D5036h) and iOS 27.4 beta 1 (24D5036l). Match the ID in parentheses.")),
            (T("Чем «Прошивка» отличается от «Комплекта»?","How do Firmware and Bundled differ?"),
             T("В «Прошивке» видны записи выбранной сборки. В «Комплекте» собраны дополнительные примеры с собственными версиями. В архиве открывается только прошивка. Например, у iPhone 17 Pro в iOS 27.2.1 (24B156) есть 679 профилей, ещё 2 примера доступны отдельно.",
               "Firmware contains entries for the selected build. Bundled holds separate examples and their own versions. The archive only shows firmware entries. For example, iPhone 17 Pro on iOS 27.2.1 (24B156) has 679 firmware profiles plus two separate examples.")),
            (T("Как искать и сравнивать?","How do I search and compare?"),
             T("В поиске профилей введи название оператора, регион или код сети. Для точного имени введи =MTN_cy. Для Кипра подойдёт @CY. Нажми «Сравнить с…» и выбери второй профиль. Кнопка «Версии» показывает тот же профиль в других сборках этой модели. Учитываются значения и их источники.",
               "Search by carrier, region or network code. Enter =MTN_cy for an exact name or @CY for Cyprus. Choose Compare with… and pick a second profile. Versions shows the same profile on other builds for this model. Comparisons include values and their sources.")),
            (T("Как читать источники значений?","How do I read a field’s source?"),
             T("«Профиль» и «Для модели» означают записи пакета. «В ОС» и региональные правила показывают отдельные настройки системы и региона. Правило может зависеть от SIM и типа сети. Если ключа в файле нет, это не означает запрет услуги. Источник под значением относится только к указанному примеру.",
               "Profile and model labels describe entries in a package. System and regional labels describe separate rules. Conditions may depend on the SIM or network type. A missing key does not imply a feature is disabled. A source applies only to the example shown.")),
            (T("Гарантирует ли профиль VoWiFi, 5G или EVS?","Does a profile guarantee Wi-Fi Calling, 5G or EVS?"),
             T("Нет. Услуги зависят и от устройства, тарифа, SIM, сети и условий оператора. На iPad в первую очередь смотри параметры передачи данных. Наличие полей для голоса и SMS не подтверждает обычные сотовые звонки с номера iPad.",
               "No. Service also depends on the device, plan, SIM, network and carrier. On iPad, start with mobile data. Voice and SMS fields do not establish that the iPad can make ordinary cellular calls from its own number.")),
            (T("Как обновить данные без замены программы?","Can I refresh data without replacing the app?"),
             T("В «Профилях» нажми «Справочник…». Выбери файл .cprx из основной версии Windows или нажми «Проверить на GitHub». Запрос отправляется по нажатию. Перед заменой проверь дату, модель, сборку, количество и размер. Обновляется набор примеров. Встроенный архив и программа останутся прежними.",
               "Go to Profiles → Reference… and select a .cprx file from the Windows app or use Check GitHub. Requests are manual. Review the date, model, build, size and contents before applying. This replaces the example set. The built-in archive and app stay unchanged.")),
            (T("Что проверяет SHA-256?","What does SHA-256 verify?"),
             T("Контрольная сумма позволяет проверить целостность набора. При загрузке дополнительно проверяется совпадение с файлом из выпуска GitHub. У записи из локального файла может быть неизвестный автор. Ни один файл CPRX не даёт разрешения на установку профилей.",
               "The checksum helps detect damaged data. A GitHub download is also matched against its release asset. A local file may have an unknown author. A CPRX file never authorizes installing profiles.")),
            (T("Как вернуть прошлый справочник?","How do I restore the previous guide?"),
             T("В «Справочнике» открой «Предыдущий набор…» и проверь его перед применением. Сохраняется одна предыдущая версия. Всегда можно вернуться к встроенным примерам. Откат справочника не меняет настройки SIM.",
               "Choose Previous set… under Reference and review before applying. Only one previous set is retained. The built-in examples remain available. Restoring a guide does not change SIM settings.")),
            (T("Что показывает история CarrierSIM и AirLift?","What does CarrierSIM or AirLift history prove?"),
             T("В «Возврате» можно открыть один локальный файл до 128 КиБ. plan.json описывает план, result.json — результат на тот момент, journal.json может сообщить о незавершённой операции. Эти файлы не доказывают, какое правило действует сейчас. Не удаляй eSIM для проверки.",
               "Recovery accepts one local file up to 128 KiB. plan.json describes the plan, result.json records a past outcome and journal.json can show an unfinished operation. These files cannot prove which rule is active today. Do not remove your eSIM for testing.")),
            (T("Как работать без интернета?","Can I use Cross offline?"),
             T("Каталоги, словарь, сравнение и открытие локальных файлов работают без интернета. Cross не проверяет GitHub при запуске. Для поиска используй Ctrl+F или ⌘F. F1 открывает эту справку, Esc возвращает на прежнюю страницу.",
               "Catalogs, the glossary, comparisons and local files work offline. Cross never contacts GitHub at startup. Use Ctrl+F or ⌘F to search. Press F1 for help and Esc to return."))
        ];
        var total=Text("",13,Muted);
        var results=PanelHost();
        void Refresh()
        {
            var rows=Stack(9);
            var terms=helpQuery.Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            foreach(var (question,answer) in answers)
            {
                if(!terms.All(t=>(question+" "+answer).Contains(t,StringComparison.OrdinalIgnoreCase)))continue;
                var text=Text(answer,15,Muted);text.LineHeight=23;
                rows.Children.Add(Box(Stack(7,Text(question,17,Ink,true),text),16));
            }
            total.Text=rows.Children.Count+" / "+answers.Length;
            results.Content=rows.Children.Count==0?None():Scroll(rows);
        }
        query=Search(helpQuery,T("Например, сравнение, RC или AirLift","Try compare, RC or AirLift"),q=>{helpQuery=q;Refresh();});
        total.Margin=new(14,0,6,0);
        var back=ActionButton(T("‹  Назад","‹  Back"),()=>Navigate(beforeHelp,en,dark));
        var title=Row("*,Auto",Text(T("Частые вопросы","Frequently asked questions"),23,Ink,true),back);
        var top=Stack(11,title,Row("*,Auto",query,total));
        top.Margin=new(0,0,0,12);Refresh();
        return Column("Auto,*",top,results);
    }
}
