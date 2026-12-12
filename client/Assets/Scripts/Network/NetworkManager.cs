using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Boardgame.Protocol;
using Google.Protobuf;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Boardgame.Network
{
    /// <summary>
    /// 서버 연결을 들고 있는 컴포넌트. 첫 씬에 하나 두면 씬이 바뀌어도 남는다.
    /// 받은 패킷은 Update(메인 스레드)에서 packetId별 처리 함수로 넘긴다.
    /// </summary>
    [DefaultExecutionOrder(-1000)] // 화면 스크립트의 OnEnable보다 먼저 Instance를 준비한다
    public sealed class NetworkManager : MonoBehaviour
    {
        private const int ConnectTimeoutMs = 5000;

        // 기본 서버 주소. SetServer로 다른 주소를 정하면 쓰지 않는다.
        [SerializeField] private string host = "127.0.0.1";
        [SerializeField] private int port = 18010;

        private readonly Dictionary<PacketId, Action<IMessage>> handlers = new Dictionary<PacketId, Action<IMessage>>();
        private string customHost; // SetServer로 정한 주소. 없으면 null
        private int customPort;
        private NetworkClient client;
        private bool dispatchPaused; // 씬을 옮기는 중이라 받은 패킷을 큐에 쌓아 두는지

        public static NetworkManager Instance { get; private set; }

        /// <summary>연결이 끊겼을 때 불린다 (끊긴 이유). Disconnect()로 직접 끊어도 불린다.</summary>
        public event Action<string> Disconnected;

        public bool IsConnected => client != null && client.IsConnected;

        /// <summary>접속할 서버 ("주소:포트").</summary>
        public string ServerAddress => $"{Host}:{Port}";

        private string Host => customHost ?? host;
        private int Port => customHost != null ? customPort : port;

        // 도메인 리로드를 끈 상태에서는 static 값이 이전 Play에서 남아 있으므로 Play를 시작할 때 비운다.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject); // 이미 있는 NetworkManager를 쓴다 (첫 씬을 다시 불러온 경우)
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            if (Instance != this)
            {
                return;
            }
            SceneManager.sceneLoaded -= OnSceneLoaded;
            // Play를 멈추거나 앱을 끌 때 연결을 닫아, 서버가 세션과 닉네임을 바로 정리하게 한다.
            client?.Close("NetworkManager 종료");
            client = null;
            Instance = null;
        }

        /// <summary>
        /// 접속할 서버를 바꾼다. 다음 ConnectAsync부터 쓴다.
        /// 주소가 달라졌는데 이미 연결되어 있거나 접속 중이면 그 연결은 끊는다.
        /// </summary>
        public void SetServer(string newHost, int newPort)
        {
            string before = ServerAddress;
            customHost = newHost;
            customPort = newPort;
            if (ServerAddress != before)
            {
                Disconnect("서버 주소 변경");
            }
        }

        /// <summary>SetServer로 정한 주소를 지우고 기본 서버 주소로 되돌린다.</summary>
        public void ResetServer()
        {
            SetServer(null, 0);
        }

        /// <summary>
        /// 서버에 접속한다. 이미 연결되어 있거나 접속 중이면 InvalidOperationException.
        /// 실패하면 예외를 던진다 (NetworkClient.ConnectAsync 참고).
        /// </summary>
        public async Task ConnectAsync()
        {
            if (client != null && !client.IsClosed)
            {
                throw new InvalidOperationException("이미 연결되어 있거나 접속 중입니다.");
            }

            var newClient = new NetworkClient();
            client = newClient;
            try
            {
                await newClient.ConnectAsync(Host, Port, ConnectTimeoutMs, destroyCancellationToken);
            }
            catch
            {
                if (client == newClient)
                {
                    client = null;
                }
                throw;
            }
            Debug.Log($"[Network] 서버 접속: {ServerAddress}");
        }

        /// <summary>패킷을 보낸다. 연결되어 있지 않으면 보내지 않고 false.</summary>
        public bool Send(PacketId id, IMessage message)
        {
            if (client == null || !client.Send(id, message))
            {
                Debug.LogWarning($"[Network] 연결되어 있지 않아 {id}를 보내지 못했습니다.");
                return false;
            }
            return true;
        }

        /// <summary>연결을 끊는다. Disconnected 이벤트는 다음 Update에서 불린다.</summary>
        public void Disconnect(string reason)
        {
            client?.Close(reason);
        }

        /// <summary>
        /// packetId 패킷을 받으면 handler를 부른다. packetId 하나에 처리 함수 하나이며, 다시 등록하면 바뀐다.
        /// </summary>
        public void SetHandler<T>(PacketId id, Action<T> handler) where T : class, IMessage
        {
            handlers[id] = message => handler((T)message);
        }

        public void RemoveHandler(PacketId id)
        {
            handlers.Remove(id);
        }

        /// <summary>
        /// 다음 씬이 열릴 때까지 받은 패킷을 처리하지 않고 쌓아 둔다. 씬을 옮기기 직전에 부른다.
        /// 씬이 바뀌는 사이에 온 패킷(예: RoomCloseNtf)이 처리할 화면이 없어 버려지지 않게 한다.
        /// </summary>
        public void PauseDispatchUntilSceneLoaded()
        {
            dispatchPaused = true;
        }

        // 새 씬의 Awake, OnEnable이 끝난 뒤 불린다. 새 화면이 처리 함수를 등록한 뒤이므로 다시 처리해도 된다.
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            dispatchPaused = false;
        }

        private void Update()
        {
            // 처리 함수 안에서 Disconnect나 ConnectAsync를 부르거나 씬을 옮길 수 있으므로 매번 다시 본다.
            while (!dispatchPaused && client != null && client.TryDequeue(out NetworkEvent networkEvent))
            {
                switch (networkEvent.Type)
                {
                    case NetworkEventType.Packet:
                        Dispatch(networkEvent.PacketId, networkEvent.Message);
                        break;
                    case NetworkEventType.UnknownPacket:
                        Debug.LogWarning($"[Network] {networkEvent.Text}");
                        break;
                    case NetworkEventType.Disconnected:
                        Debug.Log($"[Network] 연결 끊김: {networkEvent.Text}");
                        client = null;
                        NotifyDisconnected(networkEvent.Text);
                        break;
                }
            }
        }

        private void Dispatch(PacketId id, IMessage message)
        {
            if (!handlers.TryGetValue(id, out Action<IMessage> handler))
            {
                Debug.LogWarning($"[Network] {id} 처리 함수가 없어 무시합니다.");
                return;
            }
            try
            {
                handler(message);
            }
            catch (Exception e)
            {
                Debug.LogException(e); // 처리 함수 하나가 실패해도 다음 패킷은 계속 처리한다
            }
        }

        private void NotifyDisconnected(string reason)
        {
            try
            {
                Disconnected?.Invoke(reason);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }
    }
}
