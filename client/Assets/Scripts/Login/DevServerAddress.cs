using System;
using System.Globalization;
using Boardgame.Network;
using TMPro;
using UnityEngine;

namespace Boardgame.Login
{
    /// <summary>
    /// 개발용: 접속할 서버 주소를 "주소:포트"로 입력받는다. 입력한 값은 기기에 저장해 다음 실행 때 다시 쓴다.
    /// 에디터와 Development Build에서만 동작하고, 그 밖의 빌드에서는 숨고 저장된 주소도 쓰지 않는다.
    /// 다른 스크립트는 이 클래스를 쓰지 않으므로, 뺄 때는 이 파일과 Login 씬의 DevServerAddress 오브젝트만 지우면 된다.
    /// </summary>
    public sealed class DevServerAddress : MonoBehaviour
    {
        private const string SaveKey = "Dev.ServerAddress";
        private const string Scheme = "tcp://"; // ngrok이 보여 주는 주소에 붙어 있다

        [SerializeField] private TMP_InputField addressInput;
        [SerializeField] private TMP_Text statusText;

        private void Awake()
        {
            if (!Debug.isDebugBuild)
            {
                gameObject.SetActive(false);
                return;
            }
            if (addressInput == null || statusText == null)
            {
                Debug.LogError("[Dev] DevServerAddress의 Address Input, Status Text를 모두 연결해야 합니다.", this);
                enabled = false;
            }
        }

        private void OnEnable()
        {
            addressInput.onEndEdit.AddListener(OnAddressEntered);
            addressInput.SetTextWithoutNotify(PlayerPrefs.GetString(SaveKey, ""));
            Apply(addressInput.text);
        }

        private void OnDisable()
        {
            if (addressInput != null)
            {
                addressInput.onEndEdit.RemoveListener(OnAddressEntered);
            }
        }

        private void OnAddressEntered(string text)
        {
            if (!Apply(text))
            {
                return; // 잘못된 값은 저장하지 않는다. 고칠 수 있게 입력칸에는 남겨 둔다
            }
            PlayerPrefs.SetString(SaveKey, text.Trim());
            PlayerPrefs.Save(); // 안드로이드에서는 앱이 갑자기 꺼질 수 있어 바로 저장한다
        }

        // 입력한 주소를 NetworkManager에 넘긴다. 비어 있으면 기본 주소를 쓴다. 형식이 틀리면 바꾸지 않고 false.
        private bool Apply(string text)
        {
            NetworkManager network = NetworkManager.Instance;
            if (network == null)
            {
                return false; // LoginScreen이 오류를 남긴다
            }
            if (string.IsNullOrWhiteSpace(text))
            {
                network.ResetServer();
                statusText.text = $"기본 서버: {network.ServerAddress}";
                return true;
            }
            if (!TryParse(text, out string host, out int port))
            {
                statusText.text = $"주소:포트 형식으로 입력해 주세요. (예: example.com:18010)\n지금 서버: {network.ServerAddress}";
                return false;
            }
            network.SetServer(host, port);
            statusText.text = $"지금 서버: {network.ServerAddress}";
            return true;
        }

        /// <summary>"주소:포트"를 나눈다. 앞뒤 공백과 "tcp://"는 떼고 본다. IPv6 주소는 지원하지 않는다.</summary>
        public static bool TryParse(string text, out string host, out int port)
        {
            host = null;
            port = 0;
            text = text.Trim();
            if (text.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(Scheme.Length);
            }

            int colon = text.IndexOf(':');
            if (colon < 0)
            {
                return false;
            }
            string hostPart = text.Substring(0, colon);
            UriHostNameType type = Uri.CheckHostName(hostPart);
            if (type != UriHostNameType.Dns && type != UriHostNameType.IPv4)
            {
                return false;
            }
            if (!int.TryParse(text.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int portPart)
                || portPart < 1 || portPart > 65535)
            {
                return false;
            }
            host = hostPart;
            port = portPart;
            return true;
        }
    }
}
