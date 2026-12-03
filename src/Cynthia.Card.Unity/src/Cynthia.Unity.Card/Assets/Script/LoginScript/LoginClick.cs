using Assets.Script.Localization;
using Autofac;
using Cynthia.Card.Client;
using Microsoft.AspNetCore.SignalR.Client;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class LoginClick : MonoBehaviour
{
    private static bool IsLogining = false;

    public InputField Username;
    public InputField Password;
    public Text LogMessage;
    public Toggle RecordStatus;
    // 可在场景里手动绑定一个输入框；不绑定时运行时会复制 Username 的输入框生成
    public InputField ServerHost;

    private GwentClientService _client;
    private LocalizationService _translator;

    private void Start()
    {
        SetupServerHostField();

        void IsOnPreservation(bool isOn)
        {
            if (isOn)
            {
                PlayerPrefs.SetString("Username", Username.text);
                PlayerPrefs.SetString("Password", Password.text);
            }
        }
        RecordStatus.isOn = PlayerPrefs.GetInt("RecordBox", 0) != 0;
        if (RecordStatus.isOn)
        {
            Username.text = PlayerPrefs.GetString("Username", "");
            Password.text = PlayerPrefs.GetString("Password", "");
        }
        RecordStatus.onValueChanged.AddListener(x =>
        {
            PlayerPrefs.SetInt("RecordBox", x ? 1 : 0);
            IsOnPreservation(x);
        });
        Username.onValueChanged.AddListener(x =>
        {
            IsOnPreservation(RecordStatus.isOn);
        });
        Password.onValueChanged.AddListener(x =>
        {
            IsOnPreservation(RecordStatus.isOn);
        });

        if (_client != null)
            return;
        _client = DependencyResolver.Container.Resolve<GwentClientService>();
        _translator = DependencyResolver.Container.Resolve<LocalizationService>();
    }

    /// <summary>登录页可改服务器地址，写回 server.ini；HubConnection 已在启动时建立，重启后生效。</summary>
    private void SetupServerHostField()
    {
        if (ServerHost == null)
        {
            if (Username == null) return;
            var copy = Instantiate(Username.gameObject, Username.transform.parent);
            copy.name = "ServerHostInput";
            var copyRect = copy.GetComponent<RectTransform>();
            var templateRect = Username.GetComponent<RectTransform>();
            if (copyRect != null && templateRect != null)
                copyRect.anchoredPosition = templateRect.anchoredPosition + new Vector2(0f, 70f);
            ServerHost = copy.GetComponent<InputField>();
        }
        if (ServerHost == null) return;

        ServerHost.contentType = InputField.ContentType.Standard;
        ServerHost.text = ServerConfig.Endpoint;
        var placeholder = ServerHost.placeholder as Text;
        if (placeholder != null) placeholder.text = "Server (domain or IP:port)";

        ServerHost.onEndEdit.AddListener(value =>
        {
            if (ServerConfig.Save(value))
            {
                if (LogMessage != null)
                    LogMessage.text = "Server saved: " + value + " / restart the client to apply";
                Debug.Log("[ServerConfig] ini: " + ServerConfig.IniPath);
            }
            else
            {
                ServerHost.text = ServerConfig.Endpoint;
                if (LogMessage != null) LogMessage.text = "Invalid server address: " + value;
            }
        });
    }

    public async void Login()
    {
        if (IsLogining)
            Debug.Log("因为是true,所以登陆请求被本地拦截");
        if (IsLogining) return;
        IsLogining = true;
        LogMessage.text = _translator.GetText("LoginMenu_LoggingIn");
        try
        {
            var hub = DependencyResolver.Container.ResolveNamed<HubConnection>("game");
            if (hub.State == HubConnectionState.Disconnected)
                await hub.StartAsync();
            await _client.Login(Username.text, Password.text);
            if (_client.User == null)
            {
                LogMessage.text = _translator.GetText("LoginMenu_WrongCredentials");
                IsLogining = false;
                return;
            }
            //Debug.Log($"用户名是:{_client.User.UserName},密码是:{_client.User.PassWord}");
            LogMessage.text = string.Format(_translator.GetText("LoginMenu_WelcomeMessage"), _client.User.PlayerName);

            //如果有未完成的对局,直接回到对局中
            if (await _client.Reconnect())
            {
                _client.ClientState = ClientState.Play;
                ClientGlobalInfo.IsReconnecting = true;
                SceneManager.LoadScene("GamePlay");
                return;
            }

            //SceneManager.LoadScene("Game");

            AsyncOperation asyncLoad = SceneManager.LoadSceneAsync("Game");
            asyncLoad.completed += (AsyncOperation op) => {
                _client.ClientState = ClientState.Standby;
                // Debug.Log("执行了!跳转后");
                IsLogining = false;
            };

            
            // Debug.Log("执行了!跳转后");
        }
        catch
        {
            //await DependencyResolver.Container.ResolveNamed<HubConnection>().Named("game").StartAsync();
            //await _client.Login(Username.text, Password.text);
            //if (_client.User == null)
            //{
            LogMessage.text = _translator.GetText("LoginMenu_LoginError");
            //"发生异常,原因或许是服务器未开启,尝试重试或者联系作者";
            //    return;
            //}
        }
        finally
        {
            // Debug.Log("执行了!finally");
            IsLogining = false;
        }
    }
    public void Clean()
    {
        Username.text = "";
        Password.text = "";
        LogMessage.text = "";
    }
    
}
