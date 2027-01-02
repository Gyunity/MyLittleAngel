// 모델 파일에 딸린 꼬리 저장 파일 하나의 자리, 읽기, 쓰기와 모델 해시. 무엇을 적는지는 모른다 (TailLimitCache, TailResultCache).
// job 폴더의 모델은 같은 폴더의 {이름}.json, 그 밖의 모델은 GLB 옆 {모델}.{이름}.json.
// 모두 뒤에서(다른 스레드) 부른다.
using System;
using System.IO;
using System.Security.Cryptography;
using MyLittleAngel.Creation.Pipeline;

public sealed class TailModelFile
{
    // 같은 모델을 다시 불러오거나 다리를 1.0으로 되돌리면, 버린 계산기의 쓰기와 새 계산기의 읽기가 겹칠 수 있다.
    // 파일을 바꿔 넣는 순간에 읽으면 저장된 값을 못 읽어 처음부터 다시 구하게 되므로 한 번에 하나만 한다. 뒤에서만 기다린다
    private static readonly object fileAccess = new();

    private readonly string modelPath;

    public string FilePath { get; }
    /// <summary>HashModel로 구한 모델 내용의 해시. 아직 구하지 않았거나 모델을 읽지 못했으면 null</summary>
    public string ModelHash { get; private set; }

    /// <param name="name">저장 파일 이름 (확장자 없이)</param>
    public TailModelFile(string modelPath, string name)
    {
        this.modelPath = modelPath;
        FilePath = PathFor(modelPath, name);
    }

    public static string PathFor(string modelPath, string name)
    {
        var full = Path.GetFullPath(modelPath);
        var dir = Path.GetDirectoryName(full);
        return File.Exists(Path.Combine(dir, DogCreationJob.FileName))
            ? Path.Combine(dir, name + ".json")
            : Path.ChangeExtension(full, "." + name + ".json");
    }

    /// <summary>모델 파일을 읽어 ModelHash를 구한다</summary>
    public void HashModel()
    {
        using var stream = File.OpenRead(modelPath);
        using var md5 = MD5.Create();
        ModelHash = BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", "");
    }

    /// <summary>저장된 글. 파일이 없으면 null</summary>
    public string Read()
    {
        lock (fileAccess) return File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;
    }

    public void Write(string text)
    {
        lock (fileAccess)
        {
            // 그사이 강아지를 지웠으면 폴더를 되살리지 않는다
            if (File.Exists(modelPath)) AtomicFile.WriteAllText(FilePath, text);
        }
    }
}
