using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static FrameworkElement RegionSign(ProfileRow row,double w=31)
        =>RegionSign(row.Region,w);
    static FrameworkElement RegionSign(Location local,double w)
    {
        if(local.Flag is not {} flag)return Glyph(local.International?"globe":"pin",w*.86,local.International?"International":"Muted");
        var tile=Card(null,0,"Clear",4,null);
        tile.Width=w;tile.Height=w*.75;
        var brush=new ImageBrush(flag){Stretch=Stretch.UniformToFill};
        tile.Background=brush;
        RenderOptions.SetBitmapScalingMode(tile,BitmapScalingMode.HighQuality);
        tile.BorderThickness=new Thickness(.65);
        tile.BorderBrush=new SolidColorBrush(Color.FromArgb(32,92,106,134));
        tile.VerticalAlignment=VerticalAlignment.Center;
        return tile;
    }
    static string FeatureTone(string value)=>value switch{"Включено" or "Есть" or "До SWB"=>"Good",
        "Нет данных" or "Не задан"=>"Muted",_=>"Secondary"};
    static FrameworkElement TitleBlock(ProfileRow row,double font=20)
    {
        var top=Cols(0,-1);
        var sign=row.OperatorImage is {} image?OperatorIdentity.Tile(image,36):RegionSign(row,36);
        top.Put(sign.Pad(0,0,13));
        top.Put(Stack(Text(row.Name,font,"Ink",true).Hint(row.Name),
            Text($"{row.Country}   ·   {row.Version}",13,"Muted",false,true).Pad(0,3)),1);
        return top;
    }
    const string Caveat="Параметры взяты из файла профиля. Работа услуг также зависит от сети, тарифа и версии системы.";
    ProfileRow? lastDetail;
    PackageData? lastDetailData;
    Firmware? lastDetailTarget;
    (string slot,string state,Location region,string notes,bool preview,bool heart,bool active,bool recommended,bool tablet,bool incoming,DownloadFailure? cause) lastFacts;
    void ClearDetailCache()
    {
        lastDetail=null;lastDetailData=null;lastDetailTarget=null;lastFacts=default;
    }
    void RenderDetail()
    {
        if(!attachedDetails){ClearDetailCache();SetProfileAccess();return;}
        if(profiles.Selected is not {} entry)
        {
            if(inspectorBody.Parent is ScrollViewer old)SmoothScroll.Cancel(old);
            detailHeader.Child=Text("О профиле",18,"Ink",true);
            inspectorBody.Child=Stack(Box("sim","Muted","Field",48,24).Center().Pad(0,34),
                Body("Выберите профиль в каталоге, чтобы посмотреть его настройки.",14).Pad(0,13));
            ClearDetailCache();previouslyShown="";SetProfileAccess();return;
        }
        // Keep the side-panel widgets, scroll offset and keyboard focus on an
        // unchanged snapshot, including repeated device reads during scrolling.
        bool incoming=!ConnectedTablet&&entry.Name is "Ufone_pk" or "Algar_br"&&MyOperatorId()=="beeline";
        var facts=(slot,entry.State,entry.Region,entry.Explanation,entry.Preview,entry.Favorite,
            entry.Current,entry.Recommended,ConnectedTablet,incoming,entry.TransferCause);
        bool animate=previouslyShown!=entry.Key||lastFacts.slot!=slot||lastDetailTarget!=profiles.Model.Target;
        if(!animate&&ReferenceEquals(lastDetail,entry)&&lastFacts==facts&&lastDetailData is {} oldData&&
           oldData.Compatibility==entry.Data.Compatibility&&oldData.SameDetails(entry.Data)&&
           PackageData.EqualMap(oldData.Features,entry.Data.Features)){SetProfileAccess();return;}
        lastDetailData=entry.Data;
        lastDetail=entry;lastFacts=facts;
        lastDetailTarget=profiles.Model.Target;
        previouslyShown=entry.Key;
        var head=Stack();
        detailHeader.Child=head;
        var caption=head.Put(Cols(-1,0));
        caption.Put(Text("О ПРОФИЛЕ",11.5,"Muted",true));
        var star=caption.Put(Icon("heart",entry.Favorite?"Убрать из избранного":"В избранное",()=>ToggleFavorite(entry),18),1);
        var heart=(Vector)star.Content;heart.Filled=entry.Favorite;heart.Ink(entry.Favorite?"Accent":"Muted");
        head.Put(TitleBlock(entry).Pad(1,7,0,12));
        var tags=head.Put(new WrapPanel());
        if(entry.Current)tags.Put(Pill("На "+Slot(slot),"Good","GoodTint","sim").Pad(0,0,5,4));
        if(entry.Recommended)tags.Put(Pill("Рекомендован","Warning","WarningTint","star").Pad(0,0,5,4));
        tags.Put(Pill(entry.Bundled?"В комплекте":entry.Available?"Скачан":entry.State=="error"?"Ошибка":"В облаке",
            entry.Available?"Good":entry.State=="error"?"Danger":"AccentInk",
            entry.Available?"GoodTint":entry.State=="error"?"DangerTint":"Tint",
            entry.Available?"verified":entry.State=="error"?"warning":"cloud").Pad(0,0,0,4));
        head.Put(Divider().Pad(0,11,0,2));
        var content=Stack();
        inspectorBody.Child=content;
        if(entry is {State:"error",TransferCause:{} cause})
        {
            content.Put(Card(Stack(
                Text("Последняя попытка",12.5,"Secondary",true),
                Body(cause.Title,14,"Danger").Pad(0,5)),14,"Subtle",12,null).Pad(0,13,0,9));
            content.Put(Body(cause.Advice,13));
        }
        else if(!entry.CanCompare)
        {
            var box=Card(Stack(Box("download","Accent","Tint",40,21).Center(),
                Text("Настройки профиля",15,"Ink",true,true).Center().Pad(0,12,0,6)),15,"Subtle",12,null);
            var about=Body(ConnectedTablet?"Скачайте пакет, чтобы проверить настройки интернета, 5G и режима модема.":"Скачайте этот пакет, чтобы увидеть настройки звонков, интернета и режима модема.",13);
            about.TextAlignment=TextAlignment.Center;
            ((StackPanel)box.Child).Put(about);
            content.Put(box.Pad(0,12,0,3));
            content.Put(Body("На компьютер сохранится один пакет. Настройки SIM останутся без изменений.",12.8).Pad(0,9,0,8));
        }
        else
        {
            if(entry.Preview)
                content.Put(Body("Параметры из проверенной прошивки Apple. Пакет ещё не сохранён.",12.9,"AccentInk").Pad(0,12,0,6));
            if(entry.Data.DeviceEvidence is {} device)
                DeviceSummary(content,device,true);
            if(entry.Data.Features.Count==0)
                content.Put(Body("В пакете не удалось прочитать параметры этой модели.").Pad(0,14,0,10));
            else
            {
                foreach(string k in ConnectedTablet?new[]{"APN интернета","Режим модема","5G по умолчанию","5G Авто по умолчанию","Выбор 5G в меню","Подпись сети LTE"}:new[]{"VoLTE по умолчанию","Приоритет звонков","VoWiFi без проверки услуги","EVS","Выбор 5G в меню","Режим модема"})
                {
                    var value=entry.Data.Features.GetValueOrDefault(k,"Нет данных");
                    string label=k=="Приоритет звонков"?"Приоритет связи":k;
                    content.Put(Fact(label,value,FeatureTone(value),13.1));
                }
            }
        }
        if(entry.CanCompare&&entry.Data.Features.TryGetValue(Handbook.Server,out var server))
            content.Put(ServiceNotice(server,compact:true).Pad(0,9,0,1));
        if(entry.Explanation.Length>0)
        {
            var shortNote=string.Join(" · ",entry.Explanation.Split(" · ").Where(x=>x!=entry.Data.Compatibility)).Trim();
            if(shortNote.Length>0)content.Put(Body(shortNote,13,"Secondary").Pad(0,10));
        }
        if(entry.Region.International)content.Put(Body(entry.Region.Note,12.5,"International").Pad(0,7));
        if(incoming)
            content.Put(Body("Для билайна есть сообщения о пропущенных входящих. Этот вариант не рекомендуется.",13,"Warning").Pad(0,10));
        var bookmark=content.Put(Btn("Гид по профилям",()=>BookForFile(profiles,entry),"book","SecondaryButton",16).Pad(0,8,0,2));
        bookmark.Hint("Отзывы, ограничения и сравнение для этой версии");
        var more=content.Put(Btn("Все сведения",()=>ViewProfile(profiles,entry),"info","QuietButton",16).Pad(0,5,0,7));
        more.Ink("AccentInk");more.HorizontalAlignment=HorizontalAlignment.Left;more.Padding=new Thickness(1,5,7,5);
        if(animate)
        {
            if(inspectorBody.Parent is ScrollViewer area)
            {
                SmoothScroll.Cancel(area);
                area.ScrollToTop();
            }
            Motion.Fade(inspectorBody,false,false,125);
        }
        SetProfileAccess();
    }
    Border ServiceCheck(bool tablet=false)
    {
        if(tablet)return BoxedInfo("Выключите Wi-Fi на iPad и проверьте доступ в интернет. Если тариф позволяет, подключите другое устройство к режиму модема. Сотовые данные и 5G зависят от покрытия, оператора и модели.","tablet");
        var content=Stack(Text("Проверка связи на каждой SIM",14.5,"Ink",true,true));
        content.Put(Body("Выберите линию в «Сотовой связи». Проверьте обычный вызов и мобильный интернет. Для VoWiFi дождитесь имени оператора с пометкой Wi-Fi и проверьте входящий и исходящий звонки.",13.4,"Secondary").Pad(0,6));
        content.Put(Body("Переключатель в меню не подтверждает регистрацию в сети. VoLTE, VoWiFi, SMS, 5G и режим модема зависят от оператора, тарифа и покрытия.",13.4,"Secondary").Pad(0,6));
        BookAction(content,CallCheckTitle,ShowCallCheck,"wifi");
        return Card(content,15,"Subtle",12,null);
    }
    static Border BoxedInfo(string value,string icon="info",string tone="Accent",string back="Hint")
    {
        var g=Cols(0,-1);
        g.Put(Glyph(icon,18,tone).Pad(0,1,11));
        g.Put(Body(value,13.4,"Secondary"),1);
        return Card(g,14,back,11,null);
    }
    async Task VerifyOriginal(CatalogPane pane,ProfileRow row)
    {
        if(LocalOnly||writing||busy||closing||pane.Model.Target is not {} target||row.Bundled||pane.Model.Row(row.Key)!=row)return;
        var known=row.Data;
        sheet.Hide();
        var result=await Run<OriginalComparison>("compare_original","Сверяем файлы с прошивкой Apple",new{target,key=row.Key},reportTarget:target);
        if(closing||result==null||!target.Same(pane.Model.Target))return;
        if(!ReferenceEquals(pane.Model.Row(row.Key)?.Data,known))
        {
            Say("Каталог изменился. Откройте карточку пакета и повторите сверку.","Warning");
            return;
        }
        bool valid=result.Matches(target,known.Key);
        if(valid&&result.Item is {} file)
        {
            valid=result.Same&&result.Signed&&file is {State:"saved",Source:"apple",Original:true,PreviewFacts:false}&&
                file.Key==known.Key&&file.Version==known.Version&&file.Name==known.Name;
            if(valid)
            {
                try{foreach(var view in ForFirmware(target))view.Model.ValidatePatch([file]);}
                catch(System.IO.InvalidDataException){valid=false;}
            }
        }
        bool clean=valid&&result.Same&&result.Signed&&result.Item!=null;
        foreach(var view in ForFirmware(target))
        {
            if(view.Model.Row(row.Key) is not {} item)continue;
            var data=clean?result.Item!:item.Data.Rejected();
            view.Sync(()=>view.Model.Apply([data]));
        }
        MarkerUpdate();SetDownloadAccess();BookRefresh(target);
        if(!valid)
        {
            const string message="Не удалось подтвердить результат сверки. Откройте каталог заново и проверьте пакет. Файлы не изменены.";
            var report=RememberProblem(SupportReport.Issue("compare_original",target,"mismatch"));
            Say(message,"Danger");
            if(!sheet.Active)ExplainProblem("Сверка не завершена",message,report);
            return;
        }
        var summary=clean?$"Все файлы совпали с оригиналом Apple ({result.Count}).":
            result.Same&&result.Signed?"Файлы совпали, но запись в кеше не прошла проверку. Пакет пока недоступен.":
            result.Same?"Файлы совпали, но подпись Apple не подтверждена. Установка недоступна.":
            $"Различий в составе или содержимом файлов — {result.Changed}. Эту копию использовать нельзя.";
        var problem=clean?null:RememberProblem(SupportReport.Issue("compare_original",target,
            !result.Same?"integrity":!result.Signed?"signature":"readback"));
        Say(summary,clean?"Good":"Warning");
        if(sheet.Active)return;
        var body=Stack(Text(row.Caption,16,"Ink",true,true));
        body.Put(Fact("Сборка",TargetName(target,models)).Pad(0,10));
        body.Put(BoxedInfo(summary,clean?"verified":"warning",clean?"Good":"Warning",
                           clean?"GoodTint":"WarningTint").Pad(0,10));
        if(result.Signed||!result.Same)
            body.Put(Body(result.Signed?"Подпись пакета из прошивки проверена.":"Подпись пакета из прошивки пока не подтверждена.",
                          13.5,result.Signed?"Secondary":"Warning").Pad(0,10));
        body.Put(Text("Отпечаток файлов из прошивки · SHA-256",12.5,"Muted",true).Pad(0,13));
        body.Put(Body(result.Fingerprint[..32]+"\n"+result.Fingerprint[32..],13.5).Pad(0,4));
        if(!clean)
            body.Put(Body("Файлы на компьютере оставлены без изменений. Для повторной проверки кеша скачайте пакет заново.").Pad(0,11));
        var buttons=new List<ActionButton>();
        if(problem!=null)buttons.Add(CopyReportButton(problem));
        buttons.Add(Btn("Готово",sheet.Dismiss,style:"Primary"));
        sheet.ShowContent("Сверка с Apple",body,buttons,clean?"verified":"warning");
    }

    void ViewProfile(CatalogPane pane,ProfileRow row)
    {
        if(writing||row.State=="checking"||pane.Model.Row(row.Key)!=row)return;
        var body=Stack();
        var top=body.Put(Cols(-1,0));
        top.Put(TitleBlock(row,21));
        top.Put(Pill(row.Bundled?"В комплекте":row.Available?"На компьютере":row.State=="error"?"Ошибка":"Не скачан",
            row.Available?"Good":row.State=="error"?"Danger":"AccentInk",
            row.Available?"GoodTint":row.State=="error"?"DangerTint":"Tint",
            row.Available?"verified":row.State=="error"?"warning":"cloud"),1);
        if(row.Region.Note!="")body.Put(Body(row.Region.Note,13.2,"International").Pad(0,13));
        if(row.Explanation!="")body.Put(BoxedInfo(row.Explanation,"star","Warning","WarningTint").Pad(0,13));
        if(pane.Model.Target is {} t)body.Put(Fact("Сборка",TargetName(t,models)).Pad(0,10));
        body.Put(Fact("Источник",row.Bundled?"Комплект CarrierPrism":"Каталог Apple"));
        if(row is {State:"error",TransferCause:{} failure})
        {
            body.Put(BoxedInfo(failure.Title,"warning","Danger","DangerTint").Pad(0,12));
            body.Put(Body(failure.Advice,13.4).Pad(0,9,0,4));
        }
        else if(!row.Bundled&&row.State is "saved" or "error")
        {
            var match=body.Put(Cols(-1,0).Pad(0,8,0,9));
            bool full=row.State=="saved"&&row.Data.Original;
            match.Put(Body(full?"Подпись подтверждена. Состав и содержимое файлов совпали с прошивкой Apple.":
                row.State=="saved"?LocalOnly?"Подпись подтверждена. Для повторной сверки с Apple нужен интернет.":"Подпись подтверждена. Можно заново сопоставить все файлы с оригиналом Apple.":
                "Копия в кеше не прошла проверку.",13.4,full?"Good":"Secondary").Pad(0,0,14)).VerticalAlignment=VerticalAlignment.Center;
            if(!LocalOnly)match.Put(Btn("Сверить с Apple",()=>_=VerifyOriginal(pane,row),"verified","Basic"),1).IsEnabled=!busy;
            if(row.CanRemove)
            {
                var remove=body.Put(RemovalButton(()=>{sheet.Hide();_=RemoveProfiles(pane,[row]);}).Pad(0,0,0,6));
                remove.HorizontalAlignment=HorizontalAlignment.Left;
                remove.IsEnabled=ready&&!busy&&!closing;
                remove.Hint("Удалить с компьютера только "+row.Caption+". Профиль на устройстве сохранится.");
            }
        }
        if(row.CanCompare&&row.Data.Features.TryGetValue(Handbook.Server,out var host))
            body.Put(ServiceNotice(host).Pad(0,7,0,8));
        if(row.Data.Compatibility!="")body.Put(Fact("Совместимость",row.Data.Compatibility));
        if(!row.Data.Eligible)body.Put(Body("Эта версия доступна для изучения. Добавление в план недоступно.",13.5,"Warning").Pad(0,12));
        var tablet=pane.Model.Target?.Tablet==true;
        var atlas=Handbook.Manual;
        var note=atlas.NoteFor(row.Name,row.Version);
        var net=atlas.ByNative(row.Name);
        var guide=Stack();
        if(tablet)BookInfo(guide,"tablet","iPad Cellular","Это пакет для передачи данных. Параметры голоса в файле не означают, что iPad умеет звонить через собственную SIM.");
        else if(note!=null)
        {
            BookInfo(guide,"book","Из гида",note.Benefit);
            guide.Put(Body(note.Risk,13.4,"Warning").Pad(0,8));
        }
        else if(net!=null)BookInfo(guide,"sim",net.Caption,net.Base);
        else BookInfo(guide,"book","Гид по профилям","Сравните этот пакет с другими и прочитайте пояснения к параметрам.");
        BookAction(guide,"Открыть в гиде",()=>BookForFile(pane,row),"book");
        body.Put(Card(guide,14,"Subtle",12,null).Pad(0,14,0,16));
        if(row.CanCompare && row.Data.Features.Count!=0)
        {
            if(row.Preview)
                body.Put(BoxedInfo("Параметры прочитаны из проверенного пакета Apple для выбранной модели. Для установки скачайте пакет на компьютер.","cloud").Pad(0,0,0,14));
            BookFacts(body,GuideFile.From(row),tablet:tablet);
            body.Put(BoxedInfo(Caveat).Pad(0,16));
            body.Put(ServiceCheck(tablet).Pad(0,12));
        }
        else body.Put(BoxedInfo(row.Available?"Параметры этой версии не удалось прочитать.":
                           LocalOnly?"На компьютере нет параметров этого пакета. Для скачивания запустите CarrierPrism без --offline.":
                           "Чтобы прочитать параметры, скачайте один пакет на компьютер. Это действие не изменит устройство.","cloud").Pad(0,16));
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
        if(row.CanCompare)buttons.Add(Btn("Сравнить",()=>{sheet.Hide();Compare(pane,row);},"compare"));
        if(CanRequest(pane,row))buttons.Add(Btn(row.Queued?"Убрать из очереди":RequiresArchive(pane,row)?"В ZIP":CanQueue(pane)?"В очередь":"Скачать",()=>{sheet.Hide();_=Fetch(pane,[row]);},row.Queued?"minus":"download","Primary"));
        else if(pane==profiles&&PlanPermitted(row))
            buttons.Add(Btn(ActionTitle(row),()=>{sheet.Hide();Place(row);},row.InPlan?"minus":"plus","Primary"));
        sheet.ShowContent("Сведения о профиле",body,buttons,"package",660);
    }
    static ComboBox Picker(string hint)
    {
        var box=new ChoicePicker{IsTextSearchEnabled=true,IsEditable=false,MinWidth=70}.NameAs(hint);
        box.SelectionChanged+=(_,_)=>box.Hint(box.SelectedItem is PhoneModel m?m.Help:box.SelectedItem?.ToString()??hint);
        return box;
    }
    void Compare(CatalogPane pane,ProfileRow row)
    {
        if(!row.CanCompare||writing||pane.Model.Row(row.Key)!=row||pane.Model.Target is not {} target)return;
        var active=NativeCurrent(pane);
        var options=pane.Model.Rows.Where(r=>r.CanCompare&&r.Data.Features.Count>0)
            .OrderByDescending(r=>r==active).ThenByDescending(r=>r.Current).ThenByDescending(r=>r.Favorite)
            .ThenByDescending(r=>r.Available).ThenBy(r=>r.Name,StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(r=>r.Sortable).ToArray();
        int right=Array.IndexOf(options,row);
        if(right<0||options.Length<2)
        {
            var note=right<0?"У выбранного профиля нет прочитанных параметров. Выберите другой.":
                "Нужны два профиля одной сборки с прочитанными параметрами. Скачайте ещё один в разделе «Загрузки».";
            sheet.ShowContent("Сравнение профилей",Body(note),[Btn("Закрыть",sheet.Dismiss),
                Btn("Загрузки",()=>{sheet.Hide();Navigate(Section.Downloads);},"download","Primary")],"compare");
            return;
        }
        var context=Stack();
        if(active!=null&&!active.CanCompare)
        {
            var tip=context.Put(Cols(-1,0).Pad(0,0,0,11));
            tip.Put(Body($"{Slot(slot)} · {active.Caption} ещё не скачан. Для сравнения сохраните его на компьютере."));
            var acquire=Btn("Скачать",null,"cloud","SecondaryButton").Pad(10);
            acquire.Click+=async (_,_)=>{
                sheet.Hide();await Fetch(pane,[active]);
                if(!sheet.Active&&!closing&&active.Available&&ReferenceEquals(row,pane.Model.Row(row.Key)))Compare(pane,row);
            };
            tip.Put(acquire,1).IsEnabled=!busy;
        }
        var entries=options.Select(r=>new BookRevision(GuideFile.From(r),Local:r.Data,
            Detail:r==active?Slot(slot):r.Bundled?"В комплекте":r.Preview?"Из прошивки":"")).ToArray();
        ShowComparison(entries,right==0?1:0,right,false,
            (pane==profiles?"Профили SIM · ":"Загрузки · ")+TargetName(target,models),context,target.Product);
    }
}
