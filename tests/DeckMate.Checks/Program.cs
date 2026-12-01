using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeckMate.Playout;
using DeckMate.Playout.ViewModels;
using DeckMate.Core;
using DeckMate.Data;
using DeckMate.Audio;
class Program
{
 [STAThread] static void Main()
 {
  if (Environment.GetCommandLineArgs().Contains("--inspect-teacher")) { InspectTeacher(); return; }
  var app = new Application();
  var window = new MainWindow();

  window.Width = 768; window.Height = 824;
  window.Loaded += async (_,_) => await Check(window, app);
  window.Show();
  app.Run();
 }
 static async Task Check(MainWindow window, Application app)
 {
  try {
   CheckColumns();
   CheckFilenameMarkers();
   var repo = new SqliteMusicLibraryRepository(LibraryPaths.DefaultDatabasePath);
   var tracks = await repo.GetAllAsync();
   Assert(tracks.Count >= 12, $"Loaded {tracks.Count} library tracks for checks");
   var decadeSearch = new LibrarySearchViewModel(repo);
   var defaultDecades = new AppSettings().LibraryDecades;
   Assert(defaultDecades.SequenceEqual(Enumerable.Range(195,8).Select(d=>d*10)), "Default decades are exactly 1950 through 2020");
   var editor = new DecadeSettingsViewModel(defaultDecades);
   editor.NewDecade="1940's"; editor.AddDecadeCommand.Execute(null);
   Assert(editor.Decades[0].Year==1940, "Added decade is placed in chronological order");
   editor.AddDecadeCommand.Execute(null);
   editor.NewDecade="1940"; editor.AddDecadeCommand.Execute(null);
   Assert(editor.Decades.Count==9, "Duplicate and invalid decades are rejected");
   editor.SelectedDecade=editor.Decades.Single(d=>d.Year==1950); editor.RemoveDecadeCommand.Execute(null);
   Assert(!editor.ToSettings().Contains(1950) && defaultDecades.Contains(1950), "Removing a decade is staged without mutating saved settings");
   var serialized=System.Text.Json.JsonSerializer.Serialize(new AppSettings { LibraryDecades=editor.ToSettings() });
   var saved=System.Text.Json.JsonSerializer.Deserialize<AppSettings>(serialized)!;
   var customSearch=new LibrarySearchViewModel(repo,decades:saved.LibraryDecades);
   Assert(customSearch.Decades.Skip(1).Select(d=>d.Year!.Value).SequenceEqual(editor.ToSettings()) && customSearch.Decades[0].Year is null, "Saved custom decades populate the filter and retain All decades");
   foreach(var option in editor.Decades.ToArray()) { editor.SelectedDecade=option; editor.RemoveDecadeCommand.Execute(null); }
   Assert(new LibrarySearchViewModel(repo,decades:editor.ToSettings()).Decades.Count==1, "Removing all configured decades retains the All decades option");
   decadeSearch.SelectedDecade = decadeSearch.Decades.Single(d => d.Year == 2000);
   await Task.Delay(400);
   Assert(decadeSearch.Results.Select(t=>t.Id).Order().SequenceEqual(tracks.Where(t=>t.ReleaseYear>=2000 && t.ReleaseYear<2010).Select(t=>t.Id).Order()), "Decade filter matches release years in the selected ten-year range");
   decadeSearch.SearchText = "Darkness";
   await Task.Delay(400);
   Assert(decadeSearch.Results.All(t=>t.ReleaseYear>=2000 && t.ReleaseYear<2010 && (t.Title?.Contains("Darkness")==true || t.Artist?.Contains("Darkness")==true)), "Decade combines with text search");
   decadeSearch.SearchText = ""; decadeSearch.SelectedDecade = decadeSearch.Decades[0];
   await Task.Delay(400);
   Assert(decadeSearch.Results.Count==tracks.Count, "All decades restores the unfiltered library");
   var grid = (DeckGridViewModel)window.DataContext;
   for(int i=0;i<10;i++) { grid.Decks[i].LoadFile(tracks[i].FilePath); grid.Decks[i].IntroText="Intro 00:29"; }
   await Task.Delay(500);
   window.UpdateLayout();
   var bitmap = new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
   bitmap.Render(window);
   var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
   using(var file=File.Create("test-host/layout.png")) encoder.Save(file);
   if (Environment.GetCommandLineArgs().Contains("--visual-only"))
   {
    var settings = new SettingsWindow { Owner=window };
    settings.Show();
    var tabs=(System.Windows.Controls.TabControl)settings.FindName("SettingsTabs");
    for (int tab=0;tab<tabs.Items.Count;tab++)
    {
     tabs.SelectedIndex=tab;
     await Task.Delay(100);
     settings.UpdateLayout();
     var shot=new RenderTargetBitmap((int)settings.ActualWidth,(int)settings.ActualHeight,96,96,PixelFormats.Pbgra32);
     shot.Render(settings);
     var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(shot));
     using var output=File.Create($"test-host/settings-{tab}.png"); png.Save(output);
    }
    settings.Close();
    Console.WriteLine("PASS: rendered main window and all settings tabs");
    return;
   }
   var deck=grid.Decks[0];
   Assert(deck.IsIdleLoaded, "Real MP3 loads through WASAPI");
   grid.Decks[1].PauseCommand.Execute(null); grid.Decks[2].PauseCommand.Execute(null);
   Assert(grid.Decks[1].QueuePosition==1 && grid.Decks[2].QueuePosition==2,"Follow queue arms in order");
   deck.PlayCommand.Execute(null); await Task.Delay(350);
   var original=deck.CurrentFilePath; deck.LoadFile(tracks[11].FilePath);
   Assert(deck.CurrentFilePath==original,"Playing deck rejects replacement");
   deck.FadeOutMs=20; await deck.StopCommand.ExecuteAsync(null); await Task.Delay(250);
   Assert(!grid.Decks[1].IsPlaying,"Manual stop does not advance queue");
   grid.Decks[1].PauseCommand.Execute(null);
   Assert(grid.Decks[2].QueuePosition==1,"Disarming closes queue gaps");
   deck.ScrubbingEnabled=true;
   deck.BeginScrub(); deck.CompleteScrub(99.99); deck.PlayCommand.Execute(null);
   await Task.Delay(600);
   Assert(grid.Decks[2].IsPlaying,"Natural end advances to armed deck");
   grid.RefreshAll();
   var search=new LibrarySearchViewModel(repo);
   search.SearchText="Beautiful"; search.SearchText="Darkness";
   await Task.Delay(500);
   Assert(search.Results.Count>0 && search.Results.All(t=>(t.Title?.Contains("Darkness")==true)||(t.Artist?.Contains("Darkness")==true)),"Latest search wins");
   search.DurationFilter="3:99";
   Assert(search.StatusText.Contains("00–59"),"Invalid duration is explained");
   using(var player = new DeckPlayer { FadeOutMs=200 }) {
    player.Load(tracks[0].FilePath,null); player.Play();
    var stopping=player.StopAsync(); player.Load(tracks[1].FilePath,null); player.Play();
    await stopping; await Task.Delay(100);
    Assert(player.State==PlayerState.Playing,"Old fade does not stop replacement audio");
   }
   using(var player=new DeckPlayer()) {
    bool rejected=false; try {player.Load(tracks[0].FilePath,"missing-device");} catch(InvalidOperationException){rejected=true;}
    Assert(rejected,"Missing assigned output does not fall back");
   }
   grid.RefreshAll();
   Assert(grid.Decks.All(d=>d.CurrentFilePath is null),"Clear all empties ten decks");
   Console.WriteLine("PASS: layout rendered to test-host/layout.png");
  } catch(Exception ex) {Console.WriteLine(ex); Environment.ExitCode=1;}
  finally {window.Close(); app.Shutdown();}
 }
 static void Assert(bool condition,string label){if(!condition)throw new Exception(label); Console.WriteLine("PASS: "+label);}
 static void CheckFilenameMarkers()
 {
  foreach(var marker in new[]{"(a)","[A]","( A )"})
   Assert(TrackMetadataParser.HasAustralianMarker($"Artist - Song{marker}.MP3"),"Australian marker: "+marker);
  foreach(var marker in new[]{"(e)","[E]","(explicit)","[EXPLICIT]","(explcit)","[ExPlCiT]","(explict)"})
   Assert(TrackMetadataParser.HasExplicitMarker($"Artist - Song{marker}.mp3"),"Explicit marker: "+marker);
  foreach(var suffix in new[]{"(a)[e]","[explicit](A)","[A](explcit)","(e)[a]"}) {
   var name=$"Artist - Song{suffix}.mp3";
   Assert(TrackMetadataParser.HasAustralianMarker(name) && TrackMetadataParser.HasExplicitMarker(name),"Combined markers: "+suffix);
   TrackMetadataParser.TryParseFileName(name,out var artist,out var title);
   Assert(artist=="Artist" && title=="Song","Markers do not leak into fallback title");
  }
  foreach(var suffix in new[]{"(a) Remix","[explicit] Live","(clean)","(a]","[e)"})
   Assert(!TrackMetadataParser.HasAustralianMarker($"Artist - Song{suffix}.mp3") && !TrackMetadataParser.HasExplicitMarker($"Artist - Song{suffix}.mp3"),"Reject non-suffix or malformed markers: "+suffix);
  var columns=new ColumnLayoutViewModel(new LibraryColumnSettings());
  foreach(var name in new[]{"Explicit","Australian"}) {columns.SelectedAvailableColumn=name; columns.AddColumnCommand.Execute(null);}
  Assert(columns.ToSettings().GetVisibleColumns().TakeLast(2).SequenceEqual(new[]{"Explicit","Australian"}),"Filename flag columns can be added and persisted");
  var repo=new SqliteMusicLibraryRepository(Path.GetFullPath($"test-host/flags-check-{Guid.NewGuid():N}.db"));
  repo.UpsertAsync(new Track {FilePath=@"C:\Example\Artist - Song[a][explcit].mp3",FileName="Artist - Song[a][explcit].mp3",Title="Song",Artist="Artist",ReleaseYear=1976,IntroMs=12000}).GetAwaiter().GetResult();
  Assert(repo.RefreshFilenameFlags()==1,"Stored filename flags refreshed without reading audio");
  var track=repo.GetAllAsync().GetAwaiter().GetResult().Single();
  Assert(track.IsAustralian && track.Explicit && track.ReleaseYear==1976 && track.IntroMs==12000 && repo.RefreshFilenameFlags()==0,"Flag refresh preserves year/intro and is idempotent");
 }
 static void InspectTeacher()
 {
  using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
  { DataSource=LibraryPaths.ResolveDatabasePath(SettingsStore.Load()), Mode=Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly }.ToString());
  connection.Open();
  using var command=connection.CreateCommand();
  command.CommandText="SELECT FilePath, Title, Artist, ReleaseYear, ReleaseDecade, LastScanned FROM Tracks WHERE Title LIKE '%Kissed%Teacher%' OR FileName LIKE '%Kissed%Teacher%'";
  using var reader=command.ExecuteReader();
  while(reader.Read()) {
   for(int i=0;i<reader.FieldCount;i++) Console.WriteLine($"{reader.GetName(i)}: {reader.GetValue(i)}");
   var path=reader.GetString(0);
   Console.WriteLine($"File accessible: {File.Exists(path)}");
   if(!File.Exists(path)) continue;
   using var file=TagLib.File.Create(path);
   Console.WriteLine($"Combined tag: Year={file.Tag.Year}; Album={file.Tag.Album}; Types={file.TagTypes}");
   foreach(var kind in new[]{TagLib.TagTypes.Id3v1,TagLib.TagTypes.Id3v2,TagLib.TagTypes.Ape}) {
    var tag=file.GetTag(kind,false); if(tag is null)continue;
    Console.WriteLine($"{kind}: Year={tag.Year}; Album={tag.Album}");
    if(tag is TagLib.Id3v2.Tag id3) foreach(var frame in id3)
     if(frame is TagLib.Id3v2.TextInformationFrame text) Console.WriteLine($"  {frame.FrameId}: {string.Join(" | ",text.Text)}");
   }
  }
 }
 static void CheckColumns()
 {
  var old=new LibraryColumnSettings { ShowTitle=false,ShowArtist=false,ShowFolder=false };
  var columns=new ColumnLayoutViewModel(old);
  Assert(columns.VisibleColumns.Take(2).SequenceEqual(new[]{"Title","Artist"}),"Legacy settings preserve required Title/Artist positions");
  Assert(columns.VisibleColumns.Contains("Intro") && columns.AvailableColumns.Contains("Folder"),"Intro added while existing optional visibility is preserved");
  foreach(var locked in new[]{"Title","Artist"}) {
   columns.SelectedVisibleColumn=locked;
   Assert(!columns.RemoveColumnCommand.CanExecute(null) && !columns.MoveUpCommand.CanExecute(null) && !columns.MoveDownCommand.CanExecute(null),"Locked column controls disabled: "+locked);
   columns.RemoveColumnCommand.Execute(null); columns.MoveDownCommand.Execute(null);
  }
  columns.SelectedVisibleColumn="Intro"; columns.MoveUpCommand.Execute(null);
  Assert(columns.VisibleColumns[2]=="Intro" && !columns.MoveUpCommand.CanExecute(null),"Optional columns cannot move ahead of Artist");
  columns.MoveDownCommand.Execute(null);
  Assert(columns.VisibleColumns[3]=="Intro","Move down changes display order");
  columns.RemoveColumnCommand.Execute(null);
  Assert(!columns.VisibleColumns.Contains("Intro") && columns.AvailableColumns.Contains("Intro"),"Remove returns Intro to available columns");
  columns.SelectedAvailableColumn="Intro"; columns.AddColumnCommand.Execute(null);
  Assert(columns.VisibleColumns.Last()=="Intro" && !columns.MoveDownCommand.CanExecute(null),"Add appends column with lower boundary enforced");
  var json=System.Text.Json.JsonSerializer.Serialize(columns.ToSettings());
  var restored=System.Text.Json.JsonSerializer.Deserialize<LibraryColumnSettings>(json)!;
  Assert(restored.GetVisibleColumns().SequenceEqual(columns.VisibleColumns),"Column visibility and order survive settings serialization");
  Assert(old.OrderedColumns is null && !old.ShowFolder,"Staged column edits leave original settings unchanged");
  var repaired=new LibraryColumnSettings { OrderedColumns=new(){"Intro","Title","Intro","Unknown","Artist"} };
  Assert(repaired.GetVisibleColumns().SequenceEqual(new[]{"Title","Artist","Intro"}),"Invalid saved order is normalized");
  var converter=new DeckMate.Playout.Converters.DurationMsToTimeConverter();
  Assert((string)converter.Convert(29900,typeof(string),null,System.Globalization.CultureInfo.InvariantCulture)=="00:29" && (string)converter.Convert(null,typeof(string),null,System.Globalization.CultureInfo.InvariantCulture)=="","Intro formatting truncates milliseconds and leaves missing tags blank");
 }
}

