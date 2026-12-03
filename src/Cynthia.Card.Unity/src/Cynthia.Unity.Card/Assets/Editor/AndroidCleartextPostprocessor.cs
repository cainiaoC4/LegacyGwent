#if UNITY_ANDROID
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor.Android;

/// <summary>
/// Android 9+ 默认禁止明文 HTTP，而本项目的服务端是 http/ws（没有 TLS）。
/// 构建时给生成的 AndroidManifest 补 INTERNET 权限与 usesCleartextTraffic=true，
/// 这样 server.ini 里填域名或 IP 都能连。服务端换成 https 后可删除本文件。
/// </summary>
public sealed class AndroidCleartextPostprocessor : IPostGenerateGradleAndroidProject
{
    private static readonly XNamespace AndroidNamespace = "http://schemas.android.com/apk/res/android";

    public int callbackOrder { get { return 0; } }

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        var manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
        var document = XDocument.Load(manifestPath);
        var manifest = document.Root;
        if (manifest == null)
            throw new InvalidDataException("Generated AndroidManifest.xml has no root element.");

        var hasInternetPermission = manifest.Elements()
            .Any(element => element.Name.LocalName == "uses-permission"
                && (string)element.Attribute(AndroidNamespace + "name") == "android.permission.INTERNET");
        if (!hasInternetPermission)
        {
            manifest.AddFirst(new XElement("uses-permission",
                new XAttribute(AndroidNamespace + "name", "android.permission.INTERNET")));
        }

        var application = manifest.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "application");
        if (application == null)
            throw new InvalidDataException("Generated AndroidManifest.xml has no application element.");

        application.SetAttributeValue(AndroidNamespace + "usesCleartextTraffic", "true");
        document.Save(manifestPath);
    }
}
#endif
