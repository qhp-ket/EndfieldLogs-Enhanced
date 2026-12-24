using System.Security.Cryptography;
using System.Text;
using EndfieldLogs.Runtime.Updates;

internal static class ReleaseSigning
{
    internal static void Verify(string purpose, byte[] data)
    {
        if (purpose == "manifest") Distribution.Parse(data);
        else if (purpose == "package") PackageInfo.ReadSigned(data);
        else throw new ArgumentException("仅支持 manifest 或 package");
    }

    internal static void Sign(string purpose, string path, ECDsa key)
    {
        var data = UpdateFiles.Read(path);
        UpdateFiles.Require(data[0] == '{', "待签名文件必须为 JSON 对象");
        var signature = Convert.ToBase64String(key.SignData(Publisher.Message(purpose, data), HashAlgorithmName.SHA256));
        byte[] result = [.. Encoding.ASCII.GetBytes(Publisher.Prefix + signature + "\","), .. data.AsSpan(1)];
        Verify(purpose, result);
        UpdateFiles.Save(path, result);
    }
}
