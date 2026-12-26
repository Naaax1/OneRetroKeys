using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms; using System.Windows.Automation;

namespace RetroKeys {
 static class Native {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr hWnd, int command);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);
  [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint idThread);
  [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);

  [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public InputUnion data; }
  [StructLayout(LayoutKind.Explicit)] public struct InputUnion {
   [FieldOffset(0)] public KEYBDINPUT keyboard;
   [FieldOffset(0)] public MOUSEINPUT mouse;
   [FieldOffset(0)] public HARDWAREINPUT hardware;
  }
  [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public UIntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, flags, time; public UIntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] public struct HARDWAREINPUT { public uint msg; public ushort low, high; }
  const uint KEYUP=2, UNICODE=4;
  static INPUT Key(ushort vk, ushort scan, uint flags) {
   INPUT i = new INPUT(); i.type=1; i.data.keyboard.vk=vk; i.data.keyboard.scan=scan; i.data.keyboard.flags=flags | ((vk>=0x21 && vk<=0x28 || vk==0x2D || vk==0x2E || vk==0x5B || vk==0x5C)?1u:0u); return i;
  }
  static bool Send(params INPUT[] input) { return SendInput((uint)input.Length,input,Marshal.SizeOf(typeof(INPUT)))==input.Length; }
  public static bool Chord(ushort modifier, ushort key) { return Send(Key(modifier,0,0),Key(key,0,0),Key(key,0,KEYUP),Key(modifier,0,KEYUP)); }
  // Modifiers exist only inside this single SendInput batch; nothing stays physically held.
  public static INPUT[] ModifiedSequence(int mask, ushort vk) {
    var sequence=new System.Collections.Generic.List<INPUT>();
    ushort[] modifiers={0x11,0x12,0x10,0x5B};
    for(int i=0;i<modifiers.Length;i++)if((mask&(1<<i))!=0)sequence.Add(Key(modifiers[i],0,0));
    sequence.Add(Key(vk,0,0));sequence.Add(Key(vk,0,KEYUP));
    for(int i=modifiers.Length-1;i>=0;i--)if((mask&(1<<i))!=0)sequence.Add(Key(modifiers[i],0,KEYUP));
    return sequence.ToArray();
  }
  public static bool Modified(int mask,ushort vk){return Send(ModifiedSequence(mask,vk));}
  public static ushort ShortcutKey(string english){
    if(english.Length!=1)return 0;
    char c=Char.ToUpperInvariant(english[0]);
    if(c>='A'&&c<='Z')return (ushort)c;
    switch(c){case ' ':return 0x20;case ',':return 0xBC;case '.':return 0xBE;case '/':case '?':return 0xBF;case ';':return 0xBA;case '\'':return 0xDE;case '[':return 0xDB;case ']':return 0xDD;case '`':return 0xC0;default:return 0;}
  }
  public static bool Tap(ushort vk) { return Send(Key(vk,0,0),Key(vk,0,KEYUP)); }
  public static bool Text(char ch) { return Send(Key(0,ch,UNICODE),Key(0,ch,UNICODE|KEYUP)); }
  public static string Language() {
    IntPtr h=GetForegroundWindow(); if(h==IntPtr.Zero) return "--";
    long layout=GetKeyboardLayout(GetWindowThreadProcessId(h,IntPtr.Zero)).ToInt64();
    int primary=(int)(layout & 0x3ff); return primary==0x19?"RU":primary==9?"EN":"--";
  }
 }

 // Tracks editable-control identity in memory only. Reads accessibility metadata (read-only state), never entered text, keystrokes or clipboard contents.
 sealed class SearchTracker:IDisposable {
  readonly System.Threading.AutoResetEvent wake=new System.Threading.AutoResetEvent(false);
  readonly object gate=new object();
  readonly System.Threading.Thread worker;
  readonly int ownPid=System.Diagnostics.Process.GetCurrentProcess().Id;
  volatile bool stopping;
  Action<string> pending;
  AutomationElement last;
  IntPtr lastWindow;
  public SearchTracker(){
    worker=new System.Threading.Thread(Loop);
    worker.IsBackground=true;worker.SetApartmentState(System.Threading.ApartmentState.MTA);worker.Start();
  }
  public static bool SearchMarker(string name){
    if(String.IsNullOrWhiteSpace(name))return false;
    string s=name.ToLowerInvariant();
    if(s.Contains("research"))return false;
    return s.Contains("search") || s.Contains("find") || s.Contains("omnibox") ||
      s.Contains("\u043F\u043E\u0438\u0441\u043A") || s.Contains("\u043D\u0430\u0439\u0442\u0438") ||
      s.Contains("\u0438\u0441\u043A\u0430\u0442\u044C") || s.Contains("\u0432\u0432\u0435\u0434\u0438\u0442\u0435 \u0437\u0430\u043F\u0440\u043E\u0441");
  }
  static bool LegacySearchControl(AutomationElement e){
    if(e==null)return false;
    var c=e.Current;
    if(c.IsPassword || !c.IsEnabled || !c.IsKeyboardFocusable)return false;
    if(c.ControlType!=ControlType.Edit && c.ControlType!=ControlType.ComboBox)return false;
    if(SearchMarker(c.AutomationId) || SearchMarker(c.Name))return true;
    // Some applications expose a search role on its immediate container.
    var p=e;
    for(int i=0;i<3;i++){
      p=TreeWalker.ControlViewWalker.GetParent(p);
      if(p==null)break;
      var parent=p.Current;
      if(parent.ControlType==ControlType.Window || parent.ControlType==ControlType.Document)break;
      if((parent.ControlType==ControlType.Group || parent.ControlType==ControlType.Pane ||
          parent.ControlType==ControlType.Custom || parent.ControlType==ControlType.ComboBox ||
          parent.ControlType==ControlType.ToolBar) &&
          (SearchMarker(parent.AutomationId)||SearchMarker(parent.Name)))return true;
    }
    return false;
  }
  // General editable fields, not just search boxes. Never inspect Value or GetText.
  public static bool AcceptInputType(int kind,bool password,bool enabled,bool focusable,bool? readOnly,bool searchCombo){
    if(password||!enabled||!focusable||readOnly==true)return false;
    if(kind==ControlType.Edit.Id)return true;
    if(kind==ControlType.ComboBox.Id)return readOnly==false||searchCombo;
    // Rich text/contenteditable providers can expose a Document or custom control.
    // Require positive evidence of editability instead of remembering a whole page.
    return readOnly==false && (kind==ControlType.Document.Id||kind==ControlType.Custom.Id||kind==ControlType.Pane.Id||kind==ControlType.Group.Id);
  }
  static bool InputControl(AutomationElement e){
    if(e==null)return false;
    var c=e.Current;
    if(c.IsPassword||!c.IsEnabled||!c.IsKeyboardFocusable)return false;
    bool? readOnly=null;
    object pattern;
    if(e.TryGetCurrentPattern(ValuePattern.Pattern,out pattern)){
      readOnly=((ValuePattern)pattern).Current.IsReadOnly;
    }else if(e.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){
      try{
        object ro=((TextPattern)pattern).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
        if(ro is bool)readOnly=(bool)ro;
      }catch(InvalidOperationException){}catch(System.Runtime.InteropServices.COMException){}
    }
    bool searchCombo=c.ControlType==ControlType.ComboBox && readOnly!=true && LegacySearchControl(e);
    return AcceptInputType(c.ControlType.Id,c.IsPassword,c.IsEnabled,c.IsKeyboardFocusable,readOnly,searchCombo);
  }
  void Capture(){
    try{
      IntPtr window=Native.GetForegroundWindow();
      if(window==IntPtr.Zero || !Native.IsWindow(window))return;
      AutomationElement e=AutomationElement.FocusedElement;
      if(e==null || e.Current.ProcessId==ownPid || !InputControl(e)||e.Current.IsOffscreen)return;
      if(Native.GetForegroundWindow()!=window)return;
      last=e;lastWindow=window;
    }catch(System.Runtime.InteropServices.COMException){}catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(UnauthorizedAccessException){}catch(Exception){}
  }
  string Restore(){
    try{
      if(last==null || lastWindow==IntPtr.Zero)return "INPUT > CLICK A FIELD FIRST";
      if(!Native.IsWindow(lastWindow)){last=null;return "INPUT > WINDOW CLOSED";}
      if(Native.IsIconic(lastWindow)){Native.ShowWindowAsync(lastWindow,9);System.Threading.Thread.Sleep(120);}
      if(Native.GetForegroundWindow()!=lastWindow){
        Native.SetForegroundWindow(lastWindow);
        System.Threading.Thread.Sleep(90);
      }
      if(!InputControl(last) || last.Current.IsOffscreen)return "INPUT > FIELD CLOSED";
      last.SetFocus();
      System.Threading.Thread.Sleep(80);
      if(Native.GetForegroundWindow()==lastWindow &&
          (last.Current.HasKeyboardFocus || Automation.Compare(last,AutomationElement.FocusedElement)))return "INPUT > RESTORED";
      return "INPUT > CANNOT FOCUS";
    }catch(ElementNotAvailableException){return "INPUT > FIELD CLOSED";}
     catch(System.Runtime.InteropServices.COMException){return "INPUT > UNAVAILABLE";}
     catch(InvalidOperationException){return "INPUT > UNAVAILABLE";}
     catch(UnauthorizedAccessException){return "INPUT > NOT ACCESSIBLE";}catch(Exception){return "INPUT > UNAVAILABLE";}
  }
  void Loop(){
    try{
      while(!stopping){
        Action<string> request;
        lock(gate){request=pending;pending=null;}
        if(request!=null){string result=Restore();try{request(result);}catch(InvalidOperationException){}}
        else Capture();
        wake.WaitOne(250);
      }
    }finally{wake.Dispose();}
  }
  public void Request(Action<string> callback){
    if(stopping)return;
    lock(gate){pending=callback;}
    try{wake.Set();}catch(ObjectDisposedException){}
  }
  public void Dispose(){stopping=true;try{wake.Set();}catch(ObjectDisposedException){}}
 }
 // Core Audio endpoint mute; never captures, records or transmits audio.
 static class Microphone {
  [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator {}
  [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IDeviceEnumerator {
    [PreserveSig] int EnumAudioEndpoints(int flow,uint state,out IntPtr collection);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
  }
  [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IDevice {
    [PreserveSig] int Activate(ref Guid iid,uint clsctx,IntPtr activationParams,[MarshalAs(UnmanagedType.IUnknown)] out object instance);
  }
  [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IEndpointVolume {
    [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int GetChannelCount(out uint channels);
    [PreserveSig] int SetMasterVolumeLevel(float level,ref Guid context);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level,ref Guid context);
    [PreserveSig] int GetMasterVolumeLevel(out float level);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel,float level,ref Guid context);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel,float level,ref Guid context);
    [PreserveSig] int GetChannelVolumeLevel(uint channel,out float level);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel,out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute,ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
  }
  static void Release(object obj){if(obj!=null && Marshal.IsComObject(obj))try{Marshal.ReleaseComObject(obj);}catch{}}
  static bool Endpoint(bool toggle,out bool muted){
    muted=false;IDeviceEnumerator enumerator=null;IDevice device=null;object volumeObject=null;
    try{
      enumerator=(IDeviceEnumerator)new Enumerator();
      if(enumerator.GetDefaultAudioEndpoint(1,0,out device)<0 || device==null)return false;
      Guid iid=typeof(IEndpointVolume).GUID;
      if(device.Activate(ref iid,23,IntPtr.Zero,out volumeObject)<0 || volumeObject==null)return false;
      IEndpointVolume volume=(IEndpointVolume)volumeObject;
      if(volume.GetMute(out muted)<0)return false;
      if(!toggle)return true;
      bool desired=!muted;Guid context=Guid.Empty;
      if(volume.SetMute(desired,ref context)<0)return false;
      return volume.GetMute(out muted)>=0 && muted==desired;
    }catch(Exception){return false;}
     finally{Release(volumeObject);Release(device);Release(enumerator);}
  }
  public static bool ReadMute(out bool muted){return Endpoint(false,out muted);}
  public static bool Toggle(out bool muted){return Endpoint(true,out muted);}
 }
 sealed class RetroPanel:Form {
  const int WS_EX_NOACTIVATE=0x08000000, WS_EX_TOOLWINDOW=0x80, WM_MOUSEACTIVATE=0x21, MA_NOACTIVATE=3;
  static readonly Color Bg=Color.FromArgb(4,11,6), Border=Color.FromArgb(36,105,47), Accent=Color.FromArgb(114,255,124), Dim=Color.FromArgb(81,148,88), KeyBg=Color.FromArgb(8,24,12), Hover=Color.FromArgb(20,50,24);
  sealed class Key {
    public Panel Box; public Label Label; public string En,Ru; public Func<bool> Action;
    public Key(Panel box,Label label,string en,string ru,Func<bool> action){Box=box;Label=label;En=en;Ru=ru;Action=action;}
  }
  System.Collections.Generic.List<Key> keys=new System.Collections.Generic.List<Key>(); Label lang,status,header; Key shiftKey;
  Timer timer,statusTimer,micTimer,deleteRepeatTimer; Control deleteRepeatOwner; IntPtr deleteRepeatWindow; const int DeleteRepeatDelay=400,DeleteRepeatInterval=65; SearchTracker searchTracker; Key searchKey,micKey,dictationKey; ToolTip tips; bool dragging,shift,resizing; Point startMouse,startWindow,resizeStartMouse; Point resizeAnchor;
  float scaleFactor=1f,resizeStartScale=1f;
  const int BaseWidth=448,BaseHeight=246,OneHeight=272,DigitHeight=34;
  int opacityPercent=100;
  Label opacityLabel,opacityLess,opacityMore;
  void ChangeOpacity(int value){opacityPercent=Math.Max(40,Math.Min(100,value));Opacity=opacityPercent/100.0;opacityLabel.Text=opacityPercent.ToString()+"%";}
  // 0=classic, 1=left-hand layout, 2=right-hand layout.
  int oneMode=0; bool ctrl,alt,win; Key ctrlKey,altKey,winKey;
  Label modeButton;
  readonly System.Collections.Generic.List<Key> oneKeys=new System.Collections.Generic.List<Key>();
  readonly System.Collections.Generic.List<Key> digitKeys=new System.Collections.Generic.List<Key>(); bool digitsShown; Label digitsButton;
  int CurrentBaseHeight{get{return (oneMode==0?BaseHeight:OneHeight)+(digitsShown?DigitHeight:0);}}
  bool IsDigitBox(Control control){foreach(Key k in digitKeys)if(k.Box==control)return true;return false;}
  bool IsHiddenBox(Control control){return (oneMode==0&&IsOneBox(control))||(!digitsShown&&IsDigitBox(control));}
  void SetDigits(bool show){if(digitsShown==show)return;EndDeleteRepeat();int oldBottom=Bottom;digitsShown=show;digitsButton.Text=show?"123 -":"123 +";foreach(Key k in digitKeys)k.Box.Visible=show;ScaleTo(scaleFactor,new Point(Left,oldBottom-ScalePixel(CurrentBaseHeight)),true);}
  int PendingMask{get{return (ctrl?1:0)|(alt?2:0)|(shift?4:0)|(win?8:0);}}
  void ClearModifiers(){ctrl=false;alt=false;shift=false;win=false;RefreshLayout();}
  bool SendVirtual(ushort vk){int mask=PendingMask;ClearModifiers();return Native.Modified(mask,vk);}
  bool SendCharacter(char ch){
    if(ctrl||alt||win){ushort vk=Native.ShortcutKey(ch.ToString());return vk!=0&&SendVirtual(vk);}
    bool ok=Native.Text(ch);ClearModifiers();return ok;
  }
  bool Quick(int mask,ushort vk){ClearModifiers();return Native.Modified(mask,vk);}
  bool ActiveModifier(Key k){return k==shiftKey&&shift || k==ctrlKey&&ctrl || k==altKey&&alt || k==winKey&&win;}
  void SetMode(int mode,bool dock){
    oneMode=mode;EndDeleteRepeat();ClearModifiers();
    modeButton.Text=mode==0?"ONE":mode==1?"ONE:L":"ONE:R";
    foreach(Key k in oneKeys)k.Box.Visible=mode!=0;
    Point anchor=Location;
    if(dock&&mode!=0){
      Rectangle a=Screen.FromPoint(Location).WorkingArea;
      anchor=new Point(mode==1?a.Left+12:a.Right-Width-12,a.Bottom-ScalePixel(CurrentBaseHeight)-12);
    }
    ScaleTo(scaleFactor,anchor,true);
  }
  Key AddOne(string name,int column,int row,Func<bool> action){
    Key k=AddKey(name,name,23+column*64+(column>=4?12:0),227+row*26,60,22,action);
    k.Label.Font=new Font("Consolas",9,FontStyle.Bold);
    oneKeys.Add(k);k.Box.Visible=false;return k;
  }
  const float MinScale=.70f,MaxScale=2.5f;
  Panel resizeGrip; Label scaleMinus,scalePlus;
  sealed class LayoutRecord {
    public Control Target; public Rectangle Original; public float FontSize; public FontStyle Style; public string Family;
    public LayoutRecord(Control control){
      Target=control;Original=control.Bounds;
      if(control is Label){FontSize=control.Font.SizeInPoints;Style=control.Font.Style;Family=control.Font.FontFamily.Name;}
    }
  }
  readonly System.Collections.Generic.List<LayoutRecord> scaleLayout=new System.Collections.Generic.List<LayoutRecord>(); string current="EN";
  public RetroPanel(){
    Text="RetroKeys One";AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;BackColor=Bg;ClientSize=new Size(BaseWidth,BaseHeight);StartPosition=FormStartPosition.Manual;
    Rectangle a=Screen.PrimaryScreen.WorkingArea;Location=new Point(a.Right-Width-18,a.Bottom-Height-18);Font=new Font("Consolas",10,FontStyle.Regular);
    header=LabelAt("RETROKEYS ONE 4.5 / n13",Accent,10,FontStyle.Bold,new Rectangle(11,5,195,25));header.Cursor=Cursors.SizeAll;header.MouseDown+=DragDown;header.MouseMove+=DragMove;header.MouseUp+=DragUp;Controls.Add(header);
    modeButton=LabelAt("ONE",Color.FromArgb(117,239,255),10,FontStyle.Bold,new Rectangle(207,5,62,25));
    modeButton.TextAlign=ContentAlignment.MiddleCenter;modeButton.Cursor=Cursors.Hand;modeButton.AccessibleName="Cycle classic, left and right hand modes";
    modeButton.Click+=(s,e)=>SetMode((oneMode+1)%3,true);Controls.Add(modeButton);
    scaleMinus=LabelAt("-",Color.FromArgb(117,239,255),11,FontStyle.Bold,new Rectangle(272,5,20,25));
    scalePlus=LabelAt("+",Color.FromArgb(117,239,255),11,FontStyle.Bold,new Rectangle(294,5,20,25));
    foreach(Label l in new Label[]{scaleMinus,scalePlus}){l.Cursor=Cursors.Hand;l.TextAlign=ContentAlignment.MiddleCenter;Controls.Add(l);}
    scaleMinus.Click+=(s,e)=>ScaleTo(scaleFactor-.12f,Location);
    scalePlus.Click+=(s,e)=>ScaleTo(scaleFactor+.12f,Location);
    Label close=LabelAt("[X]",Accent,10,FontStyle.Bold,new Rectangle(406,5,32,25));close.Cursor=Cursors.Hand;close.TextAlign=ContentAlignment.MiddleCenter;close.Click+=(s,e)=>Close();Controls.Add(close);
    AddKey("RU / EN","RU / EN",10,34,76,32,()=>Native.Chord(0x5B,0x20));
    AddKey(",",",",90,34,32,32,()=>SendCharacter(','));
    AddKey(".",".",126,34,32,32,()=>SendCharacter('.'));
    Key back=AddKey("\u2190","\u2190",162,34,100,32,()=>SendVirtual(0x08));
    back.Label.Text="";
    back.Label.AccessibleName="Backspace";
    back.Label.Paint+=(s,e)=>{var state=e.Graphics.Save();try{e.Graphics.ScaleTransform(back.Label.Width/100f,back.Label.Height/32f);DrawOutlineArrow(e.Graphics);}finally{e.Graphics.Restore(state);}};
    AddKey("/","/",266,34,32,32,()=>SendCharacter('/'));
    dictationKey=AddKey("MIC","MIC",302,34,41,32,()=>Native.Chord(0x5B,0x48));
    micKey=AddKey("MUTE","MUTE",347,34,41,32,()=>true);
    micKey.Label.Text="--";micKey.Label.AccessibleName="Toggle default microphone mute";
    micKey.Label.ForeColor=Dim;
    searchKey=AddKey("SEARCH","SEARCH",392,34,46,32,()=>true);
    searchKey.Label.Text="";
    searchKey.Label.AccessibleName="Restore last editable input field";
    searchKey.Label.Paint+=(s,e)=>{var state=e.Graphics.Save();try{e.Graphics.ScaleTransform(searchKey.Label.Width/46f,searchKey.Label.Height/32f);DrawSearchIcon(e.Graphics);}finally{e.Graphics.Restore(state);}};
    tips=new ToolTip();
    tips.SetToolTip(dictationKey.Label,"\u0413\u043E\u043B\u043E\u0441\u043E\u0432\u043E\u0439 \u0432\u0432\u043E\u0434 (Win+H)");
    tips.SetToolTip(micKey.Label,"\u0412\u043A\u043B\u044E\u0447\u0438\u0442\u044C / \u0432\u044B\u043A\u043B\u044E\u0447\u0438\u0442\u044C \u043E\u0441\u043D\u043E\u0432\u043D\u043E\u0439 \u043C\u0438\u043A\u0440\u043E\u0444\u043E\u043D");
    micTimer=new Timer();micTimer.Interval=1200;micTimer.Tick+=(s,e)=>RefreshMicState();
    Shown+=(s,e)=>{RefreshMicState();micTimer.Start();};
    tips.SetToolTip(searchKey.Label,"Return to the last editable field (search, message or text; passwords excluded)");
    Shown+=(s,e)=>{searchTracker=new SearchTracker();};
    AddRow("\u0060qwertyuiop[]","ёйцукенгшщзхъ",73);
    AddRow("asdfghjkl;'","фывапролджэ",104);
    AddRow("zxcvbnm,./","ячсмитьбю.",135);
    Key esc=AddKey("ESC","ESC",10,167,37,22,()=>SendVirtual(0x1B));
    Key tab=AddKey("TAB","TAB",50,167,37,22,()=>SendVirtual(0x09));
    ctrlKey=AddKey("CTRL","CTRL",90,167,42,22,()=>{ctrl=!ctrl;RefreshLayout();return true;});
    Key windows=AddKey("WIN","WIN",135,167,38,22,()=>Quick(0,0x5B));
    altKey=AddKey("ALT","ALT",176,167,37,22,()=>{alt=!alt;RefreshLayout();return true;});
    winKey=AddKey("WIN+","WIN+",216,167,42,22,()=>{win=!win;RefreshLayout();return true;});
    Key home=AddKey("HOME","HOME",268,167,42,22,()=>SendVirtual(0x24));
    Key end=AddKey("END","END",313,167,38,22,()=>SendVirtual(0x23));
    Key del=AddKey("DEL","DEL",354,167,38,22,()=>SendVirtual(0x2E));
    Key next=AddKey("NEXT","NEXT",395,167,43,22,()=>Quick(2,0x09));
    tips.SetToolTip(winKey.Label,"Press WIN+ and then a letter, e.g. E (Explorer)");
    tips.SetToolTip(windows.Label,"Open Windows Start menu");
    tips.SetToolTip(next.Label,"Switch window (Alt+Tab)");
    foreach(Key k in new Key[]{esc,tab,ctrlKey,windows,altKey,winKey,home,end,del,next}){k.Label.Font=new Font("Consolas",9,FontStyle.Bold);k.Label.ForeColor=Color.FromArgb(117,239,255);k.Label.AccessibleName=k.En;}
    
    opacityLess=LabelAt("-",Color.FromArgb(255,220,112),11,FontStyle.Bold,new Rectangle(320,5,18,25));
    opacityLabel=LabelAt("100%",Color.FromArgb(255,220,112),9,FontStyle.Bold,new Rectangle(339,5,39,25));
    opacityMore=LabelAt("+",Color.FromArgb(255,220,112),11,FontStyle.Bold,new Rectangle(379,5,23,25));
    foreach(Label l in new Label[]{opacityLess,opacityLabel,opacityMore}){l.Cursor=Cursors.Hand;l.TextAlign=ContentAlignment.MiddleCenter;Controls.Add(l);}
    opacityLess.AccessibleName="Decrease opacity";opacityMore.AccessibleName="Increase opacity";opacityLabel.AccessibleName="Restore full opacity";
    opacityLess.Click+=(s,e)=>ChangeOpacity(opacityPercent-10);
    opacityMore.Click+=(s,e)=>ChangeOpacity(opacityPercent+10);
    opacityLabel.Click+=(s,e)=>ChangeOpacity(100);
    tips.SetToolTip(opacityLabel,"Opacity: click to reset to 100%");
    tips.SetToolTip(opacityLess,"Reduce opacity (minimum 40%)");
    tips.SetToolTip(opacityMore,"Increase opacity");
    shiftKey=AddKey("SHIFT","SHIFT",10,193,70,30,()=>{shift=!shift;RefreshLayout();return true;});
    AddKey("SPACE","SPACE",85,193,183,30,()=>SendCharacter(' '));
    AddKey("?","?",273,193,31,30,()=>SendCharacter('?'));
    AddKey("BKSP","BKSP",309,193,63,30,()=>SendVirtual(0x08));
    AddKey("ENTER","ENTER",377,193,61,30,()=>SendVirtual(0x0D));
    
    AddOne("ALL",0,0,()=>Quick(1,0x41));
    AddOne("CUT",1,0,()=>Quick(1,0x58));
    AddOne("COPY",2,0,()=>Quick(1,0x43));
    AddOne("PASTE",3,0,()=>Quick(1,0x56));
    AddOne("UNDO",4,0,()=>Quick(1,0x5A));
    AddOne("REDO",5,0,()=>Quick(1,0x59));
    foreach(Key k in oneKeys){
      if(k.En=="UNDO"||k.En=="REDO")k.Label.ForeColor=Color.FromArgb(255,220,112);
    }
    tips.SetToolTip(modeButton,"Classic / left hand / right hand. Click to switch.");
    foreach(Key k in oneKeys){k.Label.AccessibleName=k.En; tips.SetToolTip(k.Label,k.En=="WIN+"?"Press WIN+ and then a letter, e.g. E (Explorer)":k.En=="ALL"?"Select all (Ctrl+A)":k.En);}
    for(int i=0;i<10;i++){char digit="1234567890"[i];ushort vk=(ushort)(0x30+digit-'0');Key k=AddKey(digit.ToString(),digit.ToString(),10+i*43,227,41,30,()=>SendVirtual(vk));k.Label.Font=new Font("Consolas",13,FontStyle.Bold);k.Label.ForeColor=Color.FromArgb(255,220,112);k.Label.AccessibleName="Digit "+digit;digitKeys.Add(k);k.Box.Visible=false;}
    lang=LabelAt("LAYOUT: --",Accent,8,FontStyle.Bold,new Rectangle(10,227,125,16));Controls.Add(lang);
    digitsButton=LabelAt("123 +",Color.FromArgb(255,220,112),9,FontStyle.Bold,new Rectangle(137,227,52,16));digitsButton.Cursor=Cursors.Hand;digitsButton.TextAlign=ContentAlignment.MiddleCenter;digitsButton.AccessibleName="Show or hide number keys";digitsButton.Click+=(s,e)=>SetDigits(!digitsShown);digitsButton.Paint+=(s,e)=>{using(Pen p=new Pen(Border))e.Graphics.DrawRectangle(p,0,0,digitsButton.Width-1,digitsButton.Height-1);};Controls.Add(digitsButton);tips.SetToolTip(digitsButton,"Show / hide number row");
    status=LabelAt("READY  /  ALWAYS ON TOP",Dim,8,FontStyle.Regular,new Rectangle(193,227,233,16));status.TextAlign=ContentAlignment.MiddleRight;Controls.Add(status);
    resizeGrip=new Panel();resizeGrip.Bounds=new Rectangle(430,228,16,16);
    resizeGrip.Cursor=Cursors.SizeNWSE;resizeGrip.AccessibleName="Resize keyboard";resizeGrip.BackColor=Bg;
    resizeGrip.Paint+=(s,e)=>DrawResizeGrip(e.Graphics,resizeGrip.Width,resizeGrip.Height);
    resizeGrip.MouseDown+=ResizeDown;resizeGrip.MouseMove+=ResizeMove;resizeGrip.MouseUp+=ResizeUp;
    resizeGrip.MouseCaptureChanged+=(s,e)=>{if(!resizeGrip.Capture)resizing=false;};
    Controls.Add(resizeGrip);
    tips.SetToolTip(resizeGrip,"\u041F\u043E\u0442\u044F\u043D\u0438\u0442\u0435 \u0434\u043B\u044F \u0438\u0437\u043C\u0435\u043D\u0435\u043D\u0438\u044F \u0440\u0430\u0437\u043C\u0435\u0440\u0430");
    tips.SetToolTip(scalePlus,"Zoom in");tips.SetToolTip(scaleMinus,"Zoom out");
    RecordLayout(this);


    timer=new Timer();timer.Interval=180;timer.Tick+=(s,e)=>RefreshLayout();timer.Start();
    statusTimer=new Timer();statusTimer.Interval=1000;statusTimer.Tick+=(s,e)=>{statusTimer.Stop();status.Text="READY  /  ALWAYS ON TOP";};
    deleteRepeatTimer=new Timer();deleteRepeatTimer.Interval=DeleteRepeatDelay;deleteRepeatTimer.Tick+=(s,e)=>DeleteRepeatTick();
    FormClosed+=(s,e)=>{EndDeleteRepeat();deleteRepeatTimer.Dispose();timer.Stop();statusTimer.Stop();if(micTimer!=null)micTimer.Stop();if(searchTracker!=null)searchTracker.Dispose();if(tips!=null)tips.Dispose();};
    RefreshLayout();
  }
  protected override bool ShowWithoutActivation {get{return true;}}
  protected override CreateParams CreateParams {get{CreateParams p=base.CreateParams;p.ExStyle|=WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW;return p;}}
  protected override void WndProc(ref Message m){if(m.Msg==WM_MOUSEACTIVATE){m.Result=(IntPtr)MA_NOACTIVATE;return;}base.WndProc(ref m);}
  protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);using(Pen p=new Pen(Border)){e.Graphics.DrawRectangle(p,0,0,ClientSize.Width-1,ClientSize.Height-1);e.Graphics.DrawLine(p,ScalePixel(10),ScalePixel(30),ScalePixel(437),ScalePixel(30));}}
  Label LabelAt(string text,Color color,float size,FontStyle style,Rectangle bounds){
    Label label=new Label();label.Text=text;label.ForeColor=color;label.BackColor=Color.Transparent;label.Font=new Font("Consolas",size,style);label.Bounds=bounds;label.TextAlign=ContentAlignment.MiddleLeft;return label;
  }
  void AddRow(string english,string russian,int y){
    if(english.Length!=russian.Length)throw new InvalidOperationException("Layout row lengths differ.");
    const int w=30,gap=3;int x=(ClientSize.Width-(english.Length*w+(english.Length-1)*gap))/2;
    for(int i=0;i<english.Length;i++){AddKey(english[i].ToString(),russian[i].ToString(),x+i*(w+gap),y,w,27,null);}
  }
  Key AddKey(string en,string ru,int x,int y,int w,int h,Func<bool> action){
    Panel box=new Panel();box.Bounds=new Rectangle(x,y,w,h);box.BackColor=KeyBg;box.Cursor=Cursors.Hand;
    Label label=LabelAt(en,KeyColor(en,y,action==null),action==null?13:10,FontStyle.Bold,new Rectangle(0,0,w,h));label.TextAlign=ContentAlignment.MiddleCenter;label.Cursor=Cursors.Hand;
    Key key=new Key(box,label,en,ru,action);keys.Add(key);
    box.Paint+=(s,e)=>{using(Pen p=new Pen(ActiveModifier(key)?Accent:Border)){e.Graphics.DrawRectangle(p,0,0,box.ClientSize.Width-1,box.ClientSize.Height-1);}};
    EventHandler enter=(s,e)=>{box.BackColor=Hover;};
    EventHandler leave=(s,e)=>{if(!box.ClientRectangle.Contains(box.PointToClient(Cursor.Position)))box.BackColor=ActiveModifier(key)?Hover:KeyBg;};
    EventHandler click=(s,e)=>Activate(key);
    foreach(Control c in new Control[]{box,label}){
      c.MouseEnter+=enter;c.MouseLeave+=leave;
      if(IsDeleteKey(en)){
        c.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left)BeginDeleteRepeat((Control)s,key);};
        c.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Left)EndDeleteRepeat();};
        c.MouseCaptureChanged+=(s,e)=>{if(deleteRepeatOwner==(Control)s && !((Control)s).Capture)EndDeleteRepeat();};
      }else c.Click+=click;
    }
    box.Controls.Add(label);Controls.Add(box);return key;
  }
  static bool IsDeleteKey(string en){return en=="\u2190" || en=="BKSP";}
  static bool CanRepeatDelete(bool held,bool captured,IntPtr originalWindow,IntPtr foregroundWindow){
    return held && captured && originalWindow!=IntPtr.Zero && originalWindow==foregroundWindow;
  }
  void BeginDeleteRepeat(Control owner,Key key){
    EndDeleteRepeat();
    IntPtr target=Native.GetForegroundWindow();
    if(target==IntPtr.Zero || target==Handle)return;
    deleteRepeatOwner=owner;deleteRepeatWindow=target;
    owner.Capture=true;
    if(deleteRepeatOwner!=owner || !owner.Capture){EndDeleteRepeat();return;}
    Activate(key); // A short press sends exactly one Backspace at mouse-down.
    deleteRepeatTimer.Interval=DeleteRepeatDelay;deleteRepeatTimer.Start();
  }
  void EndDeleteRepeat(){
    Control old=deleteRepeatOwner;
    deleteRepeatOwner=null;deleteRepeatWindow=IntPtr.Zero;
    if(deleteRepeatTimer!=null)deleteRepeatTimer.Stop();
    if(old!=null && !old.IsDisposed && old.Capture)old.Capture=false;
  }
  void DeleteRepeatTick(){
    if(deleteRepeatOwner==null || !CanRepeatDelete(
      (Control.MouseButtons & MouseButtons.Left)!=0,
      deleteRepeatOwner.Capture,deleteRepeatWindow,Native.GetForegroundWindow())){
      EndDeleteRepeat();return;
    }
    if(!Native.Tap(0x08)){EndDeleteRepeat();return;}
    deleteRepeatTimer.Interval=DeleteRepeatInterval;
  }
  int ScalePixel(int n){return (int)Math.Round(n*scaleFactor);}
  void RecordLayout(Control parent){
    foreach(Control c in parent.Controls){scaleLayout.Add(new LayoutRecord(c));RecordLayout(c);}
  }
  void ScaleTo(float requested,Point anchor,bool force=false){
    Rectangle area=Screen.FromPoint(anchor).WorkingArea;
    float limit=Math.Min(MaxScale,Math.Min(area.Width/(float)BaseWidth,area.Height/(float)CurrentBaseHeight));
    float low=Math.Min(MinScale,limit);
    float next=Math.Max(low,Math.Min(limit,requested));
    int w=(int)Math.Round(BaseWidth*next),h=(int)Math.Round(CurrentBaseHeight*next);
    if(!force && w==ClientSize.Width && h==ClientSize.Height)return;
    scaleFactor=next;
    SuspendLayout();
    try{
      ClientSize=new Size(w,h);
      foreach(LayoutRecord r in scaleLayout){
        if(r.Target.IsDisposed)continue;
        Rectangle b=r.Original;
        bool footer=r.Target==lang||r.Target==status||r.Target==resizeGrip||r.Target==digitsButton;
        if(oneMode!=0 && (footer||IsDigitBox(r.Target)))b.Offset(0,OneHeight-BaseHeight);
        if(digitsShown&&footer)b.Offset(0,DigitHeight);
        if(oneMode==2){foreach(Key k in oneKeys)if(r.Target==k.Box){b.X=BaseWidth-b.Right;break;}}
        int left=ScalePixel(b.Left),top=ScalePixel(b.Top);
        if(r.Target is Label && r.Target.Parent is Panel && b.Left==0 && b.Top==0)
          r.Target.Bounds=r.Target.Parent.ClientRectangle;
        else r.Target.Bounds=new Rectangle(left,top,Math.Max(1,ScalePixel(b.Right)-left),Math.Max(1,ScalePixel(b.Bottom)-top));
        if(r.FontSize>0){
          Font old=r.Target.Font;
          r.Target.Font=new Font(r.Family,Math.Max(5f,r.FontSize*scaleFactor),r.Style,GraphicsUnit.Point);
          old.Dispose();
        }
        r.Target.Invalidate();
      }
      Location=new Point(Math.Max(area.Left,Math.Min(anchor.X,area.Right-Width)),Math.Max(area.Top,Math.Min(anchor.Y,area.Bottom-Height)));
    }finally{ResumeLayout(false);Invalidate(true);}
  }
  void DrawResizeGrip(Graphics g,int w,int h){
    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    using(Pen p=new Pen(Dim,Math.Max(1f,scaleFactor))){
      for(int i=1;i<=3;i++){float d=i*4f*scaleFactor;g.DrawLine(p,w-d-1,h-2,w-2,h-d-1);}
    }
  }
  void ResizeDown(object sender,MouseEventArgs e){
    if(e.Button!=MouseButtons.Left)return;
    resizing=true;resizeStartMouse=Cursor.Position;resizeStartScale=scaleFactor;resizeAnchor=Location;resizeGrip.Capture=true;
  }
  void ResizeMove(object sender,MouseEventArgs e){
    if(!resizing)return;
    if((Control.MouseButtons&MouseButtons.Left)==0){resizing=false;resizeGrip.Capture=false;return;}
    Point p=Cursor.Position;
    float dx=(p.X-resizeStartMouse.X)/(float)BaseWidth,dy=(p.Y-resizeStartMouse.Y)/(float)CurrentBaseHeight;
    float change=Math.Abs(dx)>Math.Abs(dy)?dx:dy;
    ScaleTo(resizeStartScale+change,resizeAnchor);
  }
  void ResizeUp(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left){resizing=false;resizeGrip.Capture=false;}}
  bool LayoutFits(Control parent){
    foreach(Control c in parent.Controls){
      if(IsHiddenBox(c))continue;
      if(!parent.ClientRectangle.Contains(c.Bounds))return false;
      foreach(Control other in parent.Controls)if(c!=other && !IsHiddenBox(other) && c.Bounds.IntersectsWith(other.Bounds))return false;
      if(!LayoutFits(c))return false;
    }
    return true;
  }
  bool IsOneBox(Control control){foreach(Key k in oneKeys)if(k.Box==control)return true;return false;}
  void DrawOutlineArrow(Graphics g){
    Point[] arrow={new Point(24,16),new Point(38,6),new Point(38,12),new Point(76,12),new Point(76,20),new Point(38,20),new Point(38,26)};
    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    using(Pen outline=new Pen(Color.FromArgb(224,255,229),1.6f)){
      outline.LineJoin=System.Drawing.Drawing2D.LineJoin.Round;
      g.DrawPolygon(outline,arrow);
    }
  }
  void DrawSearchIcon(Graphics g){
    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    using(Pen p=new Pen(Color.FromArgb(117,239,255),2f)){
      p.StartCap=System.Drawing.Drawing2D.LineCap.Round;p.EndCap=System.Drawing.Drawing2D.LineCap.Round;
      g.DrawEllipse(p,12,5,15,15);g.DrawLine(p,25,18,33,26);
    }
  }
  Color KeyColor(string en,int y,bool letter){
    if(letter){return y==73?Color.FromArgb(117,239,255):y==104?Accent:Color.FromArgb(255,220,112);}
    if(en=="RU / EN"||en=="SHIFT")return Color.FromArgb(117,239,255);
    if(en==","||en=="."||en=="?")return Color.FromArgb(255,220,112);
    if(en=="MIC"||en=="/")return Color.FromArgb(255,126,207);
    if(en=="BKSP")return Color.FromArgb(255,157,92);
    if(en=="ENTER")return Color.FromArgb(185,155,255);
    return Accent;
  }
  string TextFor(Key key){string t=current=="RU"?key.Ru:key.En;return shift&&key.Action==null?t.ToUpperInvariant():t;}
  void RefreshLayout(){
    string actual=Native.Language();if(actual=="RU"||actual=="EN")current=actual;
    foreach(Key k in keys){if(k.Action==null)k.Label.Text=TextFor(k);}
    if(shiftKey!=null){shiftKey.Label.Text=shift?"SHIFT*":"SHIFT";shiftKey.Box.BackColor=shift?Hover:KeyBg;shiftKey.Box.Invalidate();}
    foreach(Key k in new Key[]{ctrlKey,altKey,winKey})if(k!=null){k.Label.Text=k.En+(ActiveModifier(k)?"*":"");k.Box.BackColor=ActiveModifier(k)?Hover:KeyBg;k.Box.Invalidate();}
    if(lang!=null)lang.Text="LAYOUT: "+current;
  }
  void ShowMicState(bool available,bool muted){
    micKey.Label.Text=available?(muted?"OFF":"ON"):"--";
    micKey.Label.ForeColor=available?(muted?Color.FromArgb(255,157,92):Accent):Dim;
  }
  void RefreshMicState(){bool muted;bool available=Microphone.ReadMute(out muted);ShowMicState(available,muted);}
  void Activate(Key key){
    RefreshLayout();
    if(key==micKey){
      bool muted;bool changed=Microphone.Toggle(out muted);
      if(changed)ShowMicState(true,muted);else RefreshMicState();
      status.ForeColor=changed?Accent:Dim;
      status.Text=changed?(muted?"MIC > MUTED":"MIC > UNMUTED"):"MIC > NOT AVAILABLE";
      statusTimer.Stop();statusTimer.Start();return;
    }
    if(key==searchKey){
      if(searchTracker==null){status.Text="INPUT > NOT READY";return;}
      statusTimer.Stop();status.Text="INPUT > RESTORING...";
      searchTracker.Request(result=>{
        if(IsDisposed || !IsHandleCreated)return;
        try{BeginInvoke((Action)(()=>{
          if(IsDisposed)return;
          status.ForeColor=result=="INPUT > RESTORED"?Accent:Dim;
          status.Text=result;statusTimer.Stop();statusTimer.Start();
        }));}catch(InvalidOperationException){}
      });
      return;
    }
    bool ok;
    if(key.Action!=null){ok=key.Action();}
    else {string t=TextFor(key);if(ctrl||alt||win){ushort vk=Native.ShortcutKey(key.En);ok=vk!=0&&SendVirtual(vk);}else ok=SendCharacter(t[0]);}
    if(key==ctrlKey||key==altKey||key==shiftKey||key==winKey){status.Text="MODIFIERS > "+((PendingMask&1)!=0?"CTRL ":"")+((PendingMask&2)!=0?"ALT ":"")+((PendingMask&4)!=0?"SHIFT ":"")+((PendingMask&8)!=0?"WIN":"");statusTimer.Stop();statusTimer.Start();return;}
    status.ForeColor=ok?Accent:Dim;status.Text=ok?"SENT  >  "+key.En:"INPUT BLOCKED  /  CHECK TARGET";
    statusTimer.Stop();statusTimer.Start();
  }
  void DragDown(object s,MouseEventArgs e){if(e.Button==MouseButtons.Left){dragging=true;startMouse=Cursor.Position;startWindow=Location;header.Capture=true;}}
  void DragMove(object s,MouseEventArgs e){if(dragging){Point p=Cursor.Position;Location=new Point(startWindow.X+p.X-startMouse.X,startWindow.Y+p.Y-startMouse.Y);}}
  void DragUp(object s,MouseEventArgs e){dragging=false;header.Capture=false;}
  public void StartOneHand(){SetMode(2,true);}
  public void PreviewDigits(){SetDigits(true);}
  public bool SelfTest(){
    string en="",ru="";foreach(Key k in keys){if(k.Action==null){en+=k.En;ru+=k.Ru;}}
    foreach(char c in "abcdefghijklmnopqrstuvwxyz")if(en.IndexOf(c)<0)return false;
    foreach(char c in "абвгдеёжзийклмнопрстуфхцчшщъыьэюя")if(ru.IndexOf(c)<0)return false;
        bool hasDelete=false, hasSlash=false, hasSignature=false, hasSearch=false, hasQuestion=false, hasMic=false, hasDictation=false;
    foreach(Key k in keys){
      if(k.En=="\u2190" && k.Label.Text=="" && k.Box.Left==162 && k.Box.Top==34 && k.Box.Width>=100 && k.Action!=null) hasDelete=true;
      if(k.En=="/" && k.Box.Top==34 && k.Action!=null)hasSlash=true;
      if(k.En=="?" && k.Ru=="?" && k.Box.Width==31 && k.Box.Top==193 && k.Action!=null)hasQuestion=true;
      if(k==searchKey && k.Box.Top==34 && k.Box.Left==392 && k.Label.Text=="")hasSearch=true;
      if(k==micKey && k.En=="MUTE" && k.Box.Left==347 && k.Label.Text=="--")hasMic=true;
      if(k==dictationKey && k.En=="MIC" && k.Box.Left==302)hasDictation=true;
    }
    foreach(Control c in Controls){
      if(IsHiddenBox(c))continue;
      if(!ClientRectangle.Contains(c.Bounds))return false;
      if(c==header && c.Text.Contains("ONE 4.5 / n13"))hasSignature=true;
      foreach(Control other in Controls){if(c!=other && !IsHiddenBox(other) && c.Bounds.IntersectsWith(other.Bounds))return false;}
    }
        using(var bmp=new Bitmap(100,32))
    using(var g=Graphics.FromImage(bmp)){
      DrawOutlineArrow(g);
      if(bmp.GetPixel(50,16).A!=0 || bmp.GetPixel(50,12).A==0 || bmp.GetPixel(16,16).A!=0 || bmp.GetPixel(84,16).A!=0)return false;
    }
        using(var bmp=new Bitmap(46,32))
    using(var g=Graphics.FromImage(bmp)){DrawSearchIcon(g);if(bmp.GetPixel(19,5).A==0 || bmp.GetPixel(19,12).A!=0)return false;}
    if(!SearchTracker.SearchMarker("Search chats") || !SearchTracker.SearchMarker("SearchBox") ||
       !SearchTracker.SearchMarker("\u041F\u043E\u0438\u0441\u043A \u0432 \u043F\u0430\u043F\u043A\u0435") ||
       SearchTracker.SearchMarker("Password") || SearchTracker.SearchMarker("Message") ||
       SearchTracker.SearchMarker("Research notes"))return false;
        if(!SearchTracker.AcceptInputType(ControlType.Edit.Id,false,true,true,false,false)||
       !SearchTracker.AcceptInputType(ControlType.Edit.Id,false,true,true,null,false)||
       !SearchTracker.AcceptInputType(ControlType.Document.Id,false,true,true,false,false)||
       !SearchTracker.AcceptInputType(ControlType.Custom.Id,false,true,true,false,false)||
       !SearchTracker.AcceptInputType(ControlType.ComboBox.Id,false,true,true,null,true)||
       SearchTracker.AcceptInputType(ControlType.Edit.Id,true,true,true,false,false)||
       SearchTracker.AcceptInputType(ControlType.Edit.Id,false,true,true,true,false)||
       SearchTracker.AcceptInputType(ControlType.Edit.Id,false,false,true,false,false)||
       SearchTracker.AcceptInputType(ControlType.Edit.Id,false,true,false,false,false)||
       SearchTracker.AcceptInputType(ControlType.Document.Id,false,true,true,null,false)||
       SearchTracker.AcceptInputType(ControlType.Button.Id,false,true,true,false,false))
      return false;
        IntPtr testWindow=new IntPtr(123);
    if(!IsDeleteKey("\u2190") || !IsDeleteKey("BKSP") || IsDeleteKey("SPACE") ||
       DeleteRepeatDelay<300 || DeleteRepeatInterval>100 ||
       !CanRepeatDelete(true,true,testWindow,testWindow) ||
       CanRepeatDelete(false,true,testWindow,testWindow) ||
       CanRepeatDelete(true,false,testWindow,testWindow) ||
       CanRepeatDelete(true,true,testWindow,new IntPtr(124)))return false;
        Point oldLocation=Location;
    ScaleTo(1.40f,oldLocation);
    if(ClientSize.Width<=BaseWidth || !LayoutFits(this))return false;
    ScaleTo(.75f,oldLocation);
    if(ClientSize.Width>=BaseWidth || !LayoutFits(this))return false;
    ScaleTo(1f,oldLocation);
    if(ClientSize.Width!=BaseWidth || ClientSize.Height!=BaseHeight || !LayoutFits(this))return false;
    if(oneKeys.Count!=6||Native.ShortcutKey("c")!=0x43)return false;
    bool gotHome=false,gotEnd=false,gotDel=false;
    foreach(Key k in keys){if(k.En=="HOME")gotHome=k.Box.Top==167&&k.Action!=null;if(k.En=="END")gotEnd=k.Box.Top==167&&k.Action!=null;if(k.En=="DEL")gotDel=k.Box.Top==167&&k.Action!=null;}
    if(!gotHome||!gotEnd||!gotDel)return false;
    ChangeOpacity(0);if(opacityPercent!=40||Math.Abs(Opacity-.4)>.01||opacityLabel.Text!="40%")return false;
    ChangeOpacity(70);if(opacityPercent!=70||Math.Abs(Opacity-.7)>.01)return false;
    ChangeOpacity(120);if(opacityPercent!=100||Opacity!=1||opacityLabel.Text!="100%")return false;
    var seq=Native.ModifiedSequence(7,0x43);
    if(seq.Length!=8||seq[0].data.keyboard.vk!=0x11||seq[3].data.keyboard.vk!=0x43||seq[4].data.keyboard.flags!=2||seq[7].data.keyboard.vk!=0x11||seq[7].data.keyboard.flags!=2)return false;
    SetMode(1,false);
    if(ClientSize.Height!=OneHeight||!LayoutFits(this)||ctrlKey.Box.Left!=90||oneKeys[0].Box.Left!=23)return false;
    ctrlKey.Action();altKey.Action();shiftKey.Action();winKey.Action();if(PendingMask!=15)return false;
    var winSeq=Native.ModifiedSequence(8,0x45);if(winSeq.Length!=4||winSeq[0].data.keyboard.vk!=0x5B||winSeq[0].data.keyboard.flags!=1||winSeq[1].data.keyboard.vk!=0x45||winSeq[3].data.keyboard.flags!=3)return false;
    ClearModifiers();if(PendingMask!=0)return false;
    SetMode(2,false);
    if(ctrlKey.Box.Left!=90||oneKeys[0].Box.Left!=BaseWidth-23-60||!LayoutFits(this))return false;
    ScaleTo(1.40f,oldLocation);if(!LayoutFits(this))return false;
    ScaleTo(.75f,oldLocation);if(!LayoutFits(this))return false;
    ScaleTo(1f,oldLocation);
    SetMode(0,false);if(ClientSize.Height!=BaseHeight||!LayoutFits(this))return false;
    if(digitKeys.Count!=10||digitsShown||digitsButton.Text!="123 +")return false;
    for(int i=0;i<10;i++){var dk=digitKeys[i];if(dk.En!="1234567890"[i].ToString()||dk.Action==null||dk.Box.Left!=10+i*43)return false;}
    for(int m=0;m<3;m++){SetMode(m,false);int h=m==0?BaseHeight:OneHeight;SetDigits(true);if(!digitsShown||digitsButton.Text!="123 -"||ClientSize.Height!=h+DigitHeight||!LayoutFits(this)||digitKeys[0].Box.Top!=227+(m==0?0:26))return false;
      ScaleTo(1.40f,oldLocation);if(!LayoutFits(this))return false;ScaleTo(.70f,oldLocation);if(!LayoutFits(this))return false;ScaleTo(1f,oldLocation);SetDigits(false);if(digitsShown||ClientSize.Height!=h||!LayoutFits(this))return false;}
    SetMode(0,false);
    return hasDelete && hasSlash && hasSignature && hasSearch && hasQuestion && hasMic && hasDictation && keys.Count==73 && (CreateParams.ExStyle & WS_EX_NOACTIVATE)!=0 && Marshal.SizeOf(typeof(Native.INPUT))==(IntPtr.Size==8?40:28);
  }
 }
 static class Program {
  [STAThread] static int Main(string[] args){
    if(args.Length>0 && args[0]=="--miccheck"){bool muted;return Microphone.ReadMute(out muted)?0:3;}
    Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
    using(var panel=new RetroPanel()){if(args.Length>0 && args[0]=="--selftest")return panel.SelfTest()?0:2;panel.StartOneHand();if(args.Length>0&&args[0]=="--preview-digits"){panel.PreviewDigits();panel.Opacity=0;panel.Show();Application.DoEvents();using(var b=new Bitmap(panel.Width,panel.Height)){panel.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));b.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"RetroKeysOne.v45.digits.png"));}return 0;}Application.Run(panel);return 0;}
  }
 }
}
