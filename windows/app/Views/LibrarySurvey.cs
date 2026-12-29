using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    const string SurveyTitle="Поиск по архиву";
    const string SurveyPicker="Параметр для поиска";

    static bool SurveySupported(GuideFile f,Firmware target)=>!f.Bundled&&f.Values.Length==31&&
        PhoneModel.MatchesBoard(target.Product,target.Hardware);

    void SurveyCommand(Panel tools,GuideFile file)
    {
        if(!SurveySupported(file,BookSet.Target))return;
        var active=bookActive;
        var button=BookCommand(tools,SurveyTitle,()=>
        {
            if(ReferenceEquals(active,bookActive)&&bookKey==file.Id&&
               ReferenceEquals(BookSet.Selected(bookKey),file))_=ShowFieldSurvey(file,BookSet.Target);
        },"search");
        button.Hint("Найти значения в профиле, дополнениях и настройках ОС. Другие модели показаны отдельно.");
    }

    void SurveyReference(Panel parent,GuideFile file,bool tablet,int index,FieldReading reading)
    {
        if(FieldContext.Platform(file)!=tablet)return;
        var citation=FieldContext.ReadingLink(file,index,reading);
        var guide=citation!=null?new GuideLink("Apple · услуги в сети "+citation.Caption,citation.Network.Url):
            Handbook.Manual.SourceFor(file,tablet,index);
        if(guide is not {Allowed:true} source)return;
        string fact=FieldContext.Declaration(file,index);
        if(fact==""&&citation!=null)fact=FieldContext.NetworkNote(file,index,reading.Secondary);
        if(fact==""&&citation!=null)fact=FieldContext.DirectoryExplanation(file,index,reading.Secondary);
        if(fact!="")parent.Put(Body(fact,12.9,"Secondary").Pad(0,7));
        var button=Btn(source.Label,()=>
        {
            if(parent.IsVisible&&sheet.Active&&!closing)OpenProject(source.Url);
        },style:"SecondaryButton");
        button.Content=Text(source.Label+" ↗",12.7,"AccentInk",true,true);
        button.HorizontalAlignment=HorizontalAlignment.Left;
        button.Padding=new Thickness(10,6,10,6);
        button.Hint(source.Label+"\n"+source.Url).NameAs("Справка к параметру · "+source.Label);
        parent.Put(button.Pad(0,7,0,1));
    }

    void OpenSurvey(StackPanel panel,ActionButton? focus=null)=>
        sheet.ShowContent(SurveyTitle,panel,[Btn("Закрыть",sheet.Dismiss,style:"Primary")],"search",706,focus:focus);

    async Task ShowFieldSurvey(GuideFile file,Firmware target,int requested=-1)
    {
        var panel=Stack();
        var loading=panel.Put(Body("Ищем "+file.Caption+" в прошивках Apple…",13.5,"Secondary"));
        var selected=bookActive;
        OpenSurvey(panel);
        try
        {
            var columns=await Task.Run(()=>FieldSurvey.Find(ProfileArchive.Open(),target,file.Name));
            if(!sheet.Owns(panel)||closing)return;
            if(columns.Length==0)
            {
                loading.Text="В архиве нет профиля с таким именем для выбранной модели. Открытая карточка сохранена.";
                return;
            }
            loading.Text=file.Caption+"  ·  "+ModelName(target.Product,models)+"  ·  "+SystemTitle(target);
            panel.Put(Text(SurveyPicker,13.3,"Ink",true,true).Pad(0,12));
            var choose=panel.Put(Picker(SurveyPicker).Pad(0,6));
            choose.ItemsSource=columns;
            var results=panel.Put(Stack());
            panel.Put(Body("Один файл может встречаться в нескольких выпусках. Число совпадений не говорит о доступности услуги на SIM.",12.9,"Secondary").Pad(0,12,0,2));

            void Examples(string title,DeclarationGroup data,bool same)
            {
                var group=Stack();
                group.Put(Text(title,14.4,"Ink",true,true));
                string lead=data.Examined==0?"Других выпусков с этим профилем в группе нет.":
                    $"Проверено каталогов — {data.Examined}"+(same?"":$" · моделей — {data.Boards}")+
                    $". Прямых значений — {data.Declared}."+
                    (data.Assisted>0?$" В других источниках — {data.Assisted}.":"")+
                    (data.Withheld>0?$" Скрытых или неоднозначных записей — {data.Withheld}.":"");
                group.Put(Body(lead,13,"Secondary").Pad(0,4));
                if(data.Entries.Length>0)
                {
                    var chart=group.Put(Stack());
                    void Draw(bool more)
                    {
                        chart.Children.Clear();
                        foreach(var example in data.Entries.Take(more?int.MaxValue:3))
                        {
                            chart.Put(Divider(9));
                            var row=chart.Put(Cols(-1,0));
                            row.Put(Text(example.Value,13.8,"AccentInk",true,true).Pad(0,1,7));
                            row.Put(Pill("× "+example.Count).Hint("Число каталогов с такой записью"),1);
                            var device=same?"":ModelName(example.Target.Product,models)+" · ";
                            string at=example.Board?"дополнение для платы":"файл профиля";
                            if(example.Alternate)at+=" · PreferredTechnologyInRoaming";
                            string prefix=example.Count>1?"Последний пример · ":"";
                            chart.Put(Body(prefix+device+example.Edition+" · профиль "+example.Revision+" · "+at,12.6,"Secondary").Pad(0,3));
                        }
                    }
                    Draw(false);
                    if(data.Entries.Length>3)
                        BookToggle(group,"Все варианты ("+data.Entries.Length+")",false,Draw);
                }
                if(data.Related.Length!=0)
                {
                    var lines=group.Put(Stack());
                    void DrawSources(bool expanded)
                    {
                        lines.Children.Clear();
                        foreach(var example in data.Related)
                        {
                            bool missing=example.Kind==ReadingSource.Omitted;
                            if(!expanded&&missing)continue;
                            lines.Put(Divider(9));
                            var row=lines.Put(Cols(-1,0));
                            string caption=missing?example.Value:example.Source+" · "+example.Value;
                            row.Put(Text(caption,13.3,missing?"Secondary":"Ink",!missing,true).Pad(0,1,7));
                            row.Put(Pill("× "+example.Count).Hint("Число каталогов с таким результатом"),1);
                            var device=same?"":ModelName(example.Target.Product,models)+" · ";
                            string at=device+example.Edition+" · профиль "+example.Revision;
                            string origin=example.Kind switch
                            {
                                ReadingSource.Region=>"Региональные настройки ОС",
                                ReadingSource.System=>"Общие настройки ОС",
                                ReadingSource.Conditional=>"Условие для типа сети",
                                ReadingSource.Companion=>"Дополнительная запись",
                                _ when example.Value=="iPad без 5G"=>"Ограничение модели",
                                _=>"Проверено в профиле"
                            };
                            lines.Put(Body(origin+" · "+example.Path,12.6,"Secondary").Pad(0,3));
                            lines.Put(Body((example.Count>1?"Последний пример · ":"")+at,12.6,"Secondary").Pad(0,2));
                        }
                    }
                    bool onlyOmissions=data.Declared+data.Assisted==0;
                    DrawSources(onlyOmissions);
                    if(!onlyOmissions&&data.Absent!=0)
                        BookToggle(group,"Где параметр не задан ("+data.Absent+")",false,DrawSources).Pad(0,7);
                }
                results.Put(Card(group,13,"Subtle",12,null).Pad(0,9));
            }

            void Render()
            {
                if(choose.SelectedItem is not SurveyColumn column)return;
                results.Children.Clear();
                var cell=FieldReading.For(file,column.Name);
                string value=cell.Kind==ReadingSource.Omitted?cell.Value:cell.Value+" · "+cell.Source;
                var actual=Stack(Text("Выбранный профиль",13.8,"Ink",true),
                    Body(value,14,"AccentInk").Pad(0,5));
                if(cell.Summaries!="")
                {
                    bool otherNetwork=column.Index==12&&cell.Summaries.StartsWith("LTE ·",StringComparison.Ordinal);
                    string prefix=otherNetwork?"Отдельно · SMS через IMS в ":"";
                    actual.Put(Body(prefix+cell.Summaries,13,"Secondary").Pad(0,4));
                }
                actual.Put(Body(cell.Path,12.7,"Secondary").Pad(0,5));
                SurveyReference(actual,file,target.Tablet,column.Index,cell);
                actual.Hint(cell.Help);
                results.Put(Card(actual,13,"Hint",12,null).Pad(0,11));
                EditionChoices(results,panel,file,selected,column,choose);
                Examples("Та же модель · другие сборки",column.Same,true);
                Examples(target.Tablet?"Другие модели iPad":"Другие модели iPhone",column.Others,false);
                results.Put(Body("Прямые значения взяты из профиля и дополнения для платы. Сведения из других прошивок показаны только для сравнения.",13,"Secondary").Pad(0,10));
            }
            choose.SelectionChanged+=(_,_)=>Render();
            bool Gap(SurveyColumn c)=>FieldReading.For(file,c.Name).Kind==ReadingSource.Omitted;
            choose.SelectedItem=columns.FirstOrDefault(c=>c.Index==requested)??
                columns.FirstOrDefault(c=>Gap(c)&&c.Same.Declared>0)??
                columns.FirstOrDefault(c=>Gap(c)&&c.Others.Declared>0)??columns.FirstOrDefault(Gap)??columns[0];
            choose.Focus();
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException)
        {
            if(sheet.Owns(panel))loading.Text="Встроенный архив не удалось прочитать. Открытый профиль сохранён.";
        }
    }
}
