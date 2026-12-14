using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace BaoLai.Client;

internal enum StorageMode { Google, Local, Legacy }

internal sealed record ClientPreferences(string AppName=ClientPreferences.DefaultName,byte[]? Logo=null,StorageMode? Mode=null) {
    public const string DefaultName="Demo Quản lý nhân sự";
    static readonly JsonSerializerOptions Options=new(){Converters={new JsonStringEnumConverter<StorageMode>()}};

    public static ClientPreferences Load(string path){
        try{
            if(File.Exists(path)&&new FileInfo(path).Length<1_000_000){
                var saved=JsonSerializer.Deserialize<ClientPreferences>(File.ReadAllBytes(path),Options);
                if(saved!=null)return saved with{AppName=saved.AppName is { Length:>0 and <=48 }?saved.AppName:DefaultName};
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(JsonException){}
        return new();
    }

    public void Save(string path)=>WriteFile(path,JsonSerializer.SerializeToUtf8Bytes(this,Options));

    internal static void WriteFile(string path,byte[] bytes){
        var directory=Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary=Path.Combine(directory,Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllBytes(temporary,bytes);
            File.Move(temporary,path,true);
        }finally{File.Delete(temporary);}
    }

    public static byte[] ReadLogo(string path){
        using var file=File.OpenRead(path);
        if(file.Length>5*1024*1024)throw new InvalidDataException("Chọn ảnh PNG hoặc JPG tối đa 5 MB.");
        var metadata=BitmapDecoder.Create(file,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
        if(metadata is not(PngBitmapDecoder or JpegBitmapDecoder))throw new InvalidDataException("Chọn ảnh PNG hoặc JPG.");
        var frame=metadata.Frames[0];
        if(frame.PixelWidth>8192||frame.PixelHeight>8192)throw new InvalidDataException("Chọn ảnh có chiều rộng và chiều cao tối đa 8.192 pixel.");
        file.Position=0;
        var image=new BitmapImage();
        image.BeginInit();
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.StreamSource=file;
        if(frame.PixelWidth>=frame.PixelHeight)image.DecodePixelWidth=Math.Min(frame.PixelWidth,256);
        else image.DecodePixelHeight=Math.Min(frame.PixelHeight,256);
        image.EndInit();
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using var normalized=new MemoryStream();
        encoder.Save(normalized);
        return normalized.ToArray();
    }

    static BitmapSource? defaultIcon;

    public static BitmapSource? DefaultIcon(){
        if(defaultIcon!=null)return defaultIcon;
        try{
            using var stream=typeof(ClientPreferences).Assembly.GetManifestResourceStream("BaoLai.Client.app.ico");
            if(stream==null)return null;
            using var buffer=new MemoryStream();
            stream.CopyTo(buffer);
            buffer.Position=0;
            var decoder=new IconBitmapDecoder(buffer,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            var best=decoder.Frames.OrderByDescending(f=>f.PixelWidth).FirstOrDefault();
            if(best==null)return null;
            var cached=new CachedBitmap(best,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            cached.Freeze();
            defaultIcon=cached;
            return defaultIcon;
        }catch(FormatException){return null;}catch(IOException){return null;}catch(NotSupportedException){return null;}
    }

    public static BitmapImage? LogoImage(byte[]? bytes){
        if(bytes==null)return null;
        try{
            using var stream=new MemoryStream(bytes);
            var image=new BitmapImage();
            image.BeginInit();
            image.StreamSource=stream;
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.EndInit();image.Freeze();
            return image;
        }catch(FormatException){return null;}catch(IOException){return null;}catch(NotSupportedException){return null;}
    }
}
