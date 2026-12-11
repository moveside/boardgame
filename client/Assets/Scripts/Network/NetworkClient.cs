using System;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Boardgame.Protocol;
using Google.Protobuf;

namespace Boardgame.Network
{
    public enum NetworkEventType
    {
        Packet,        // 패킷을 받음
        UnknownPacket, // 모르는 packetId라 무시함 (로그만 남긴다)
        Disconnected,  // 연결이 끊김
    }

    /// <summary>수신 스레드가 메인 스레드로 넘기는 일 하나.</summary>
    public readonly struct NetworkEvent
    {
        public readonly NetworkEventType Type;
        public readonly PacketId PacketId; // Packet, UnknownPacket일 때
        public readonly IMessage Message;  // Packet일 때
        public readonly string Text;       // Disconnected: 끊긴 이유, UnknownPacket: 로그 문구

        private NetworkEvent(NetworkEventType type, PacketId packetId, IMessage message, string text)
        {
            Type = type;
            PacketId = packetId;
            Message = message;
            Text = text;
        }

        public static NetworkEvent ForPacket(PacketId packetId, IMessage message)
        {
            return new NetworkEvent(NetworkEventType.Packet, packetId, message, null);
        }

        public static NetworkEvent ForUnknownPacket(ushort packetId, int bodyLength)
        {
            return new NetworkEvent(NetworkEventType.UnknownPacket, (PacketId)packetId, null,
                $"모르는 packetId 0x{packetId:X4} ({bodyLength}byte)를 무시합니다.");
        }

        public static NetworkEvent ForDisconnect(string reason)
        {
            return new NetworkEvent(NetworkEventType.Disconnected, PacketId.None, null, reason);
        }
    }

    /// <summary>
    /// 서버와의 TCP 연결 하나. 한 번 닫히면 다시 쓰지 않고 새로 만든다.
    /// 수신은 백그라운드 스레드에서 하고, 받은 패킷과 연결 끊김은 이벤트 큐에 넣는다.
    /// Unity API는 쓰지 않는다. 큐는 메인 스레드에서 TryDequeue로 꺼낸다 (NetworkManager.Update).
    /// </summary>
    public sealed class NetworkClient
    {
        private readonly ConcurrentQueue<NetworkEvent> events = new ConcurrentQueue<NetworkEvent>();
        private readonly object sendLock = new object();
        private TcpClient tcp;
        private volatile NetworkStream stream; // 접속이 끝나면 설정된다
        private int closed;                    // 1이면 닫힘. Interlocked/Volatile로만 다룬다

        /// <summary>접속이 끝났고 아직 닫히지 않았는지.</summary>
        public bool IsConnected => stream != null && !IsClosed;

        /// <summary>닫혔는지 (접속 실패 포함).</summary>
        public bool IsClosed => Volatile.Read(ref closed) == 1;

        /// <summary>
        /// 서버에 접속하고 수신 스레드를 시작한다. 한 객체에서 한 번만 부를 수 있다.
        /// 실패하면 예외를 던진다: 시간 초과면 TimeoutException, 취소되면 OperationCanceledException,
        /// 그 밖의 접속 실패는 SocketException 등.
        /// </summary>
        public async Task ConnectAsync(string host, int port, int timeoutMs, CancellationToken cancellationToken)
        {
            if (tcp != null)
            {
                throw new InvalidOperationException("NetworkClient는 한 번만 접속할 수 있습니다.");
            }

            var client = new TcpClient();
            tcp = client;
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    Task connect = client.ConnectAsync(host, port);
                    Task delay = Task.Delay(timeoutMs, timeout.Token);
                    if (await Task.WhenAny(connect, delay).ConfigureAwait(false) != connect)
                    {
                        ObserveException(connect); // 아래 catch에서 소켓을 닫으면 connect도 예외로 끝난다
                        cancellationToken.ThrowIfCancellationRequested();
                        throw new TimeoutException($"{timeoutMs}ms 안에 {host}:{port}에 접속하지 못했습니다.");
                    }
                    timeout.Cancel(); // 남은 타이머 정리
                    await connect.ConfigureAwait(false); // 접속 실패면 여기서 예외
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (IsClosed)
                {
                    throw new OperationCanceledException("접속하는 동안 Close가 불렸습니다.");
                }
                client.NoDelay = true; // 작은 패킷을 모으지 않고 바로 보낸다 (Nagle 끔)
            }
            catch
            {
                Interlocked.Exchange(ref closed, 1);
                client.Close();
                throw;
            }

            stream = client.GetStream();
            var receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "NetworkClient Receive" };
            receiveThread.Start();
        }

        /// <summary>
        /// 패킷을 보낸다. 접속 전이거나 닫힌 연결이면 보내지 않고 false.
        /// 패킷이 작아서 부른 스레드에서 바로 쓴다 (소켓 송신 버퍼가 가득 차 있으면 잠깐 기다릴 수 있다).
        /// </summary>
        public bool Send(PacketId id, IMessage message)
        {
            NetworkStream s = stream;
            if (s == null || IsClosed)
            {
                return false;
            }

            byte[] packet = PacketCodec.Encode(id, message);
            try
            {
                lock (sendLock)
                {
                    s.Write(packet, 0, packet.Length);
                }
                return true;
            }
            catch (Exception e)
            {
                Close($"{id} 송신 중 오류: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// 연결을 닫는다. 접속된 적이 있으면 처음 닫을 때 한 번만 Disconnected 이벤트를 넣는다.
        /// 어느 스레드에서 불러도 되고, 여러 번 불러도 된다.
        /// </summary>
        public void Close(string reason)
        {
            if (Interlocked.Exchange(ref closed, 1) == 1)
            {
                return;
            }
            if (stream != null)
            {
                events.Enqueue(NetworkEvent.ForDisconnect(reason));
            }

            TcpClient client = tcp;
            if (client == null)
            {
                return;
            }
            try
            {
                // Read에서 기다리는 수신 스레드를 깨운다. 플랫폼에 따라 Close만으로는 깨어나지 않을 수 있다.
                client.Client?.Shutdown(SocketShutdown.Both);
            }
            catch (Exception)
            {
                // 이미 끊긴 소켓이면 Shutdown이 실패할 수 있다. 어차피 아래에서 닫는다.
            }
            client.Close();
        }

        /// <summary>쌓인 이벤트를 하나 꺼낸다. 메인 스레드에서 부른다.</summary>
        public bool TryDequeue(out NetworkEvent networkEvent)
        {
            return events.TryDequeue(out networkEvent);
        }

        // 수신 스레드. PROTOCOL.md 2장 "수신 처리 규칙"대로 패킷 경계를 맞춰 읽는다.
        private void ReceiveLoop()
        {
            NetworkStream s = stream;
            var header = new byte[PacketCodec.HeaderSize];
            try
            {
                while (true)
                {
                    if (!ReadExactly(s, header, header.Length))
                    {
                        Close("서버가 연결을 닫았습니다.");
                        return;
                    }

                    var (bodyLength, packetId) = PacketCodec.ReadHeader(header);
                    if (bodyLength > PacketCodec.MaxBodySize)
                    {
                        Close($"본문이 최대 크기를 넘는 패킷을 받았습니다 (packetId 0x{packetId:X4}, {bodyLength}byte).");
                        return;
                    }

                    var body = new byte[bodyLength];
                    if (!ReadExactly(s, body, body.Length))
                    {
                        Close("서버가 연결을 닫았습니다.");
                        return;
                    }

                    if (!PacketCodec.TryGetParser(packetId, out MessageParser parser))
                    {
                        // 버전 차이로 모르는 패킷이 와도 연결은 유지한다.
                        events.Enqueue(NetworkEvent.ForUnknownPacket(packetId, body.Length));
                        continue;
                    }

                    IMessage message;
                    try
                    {
                        message = parser.ParseFrom(body);
                    }
                    catch (InvalidProtocolBufferException e)
                    {
                        Close($"{(PacketId)packetId} 파싱에 실패했습니다: {e.Message}");
                        return;
                    }
                    events.Enqueue(NetworkEvent.ForPacket((PacketId)packetId, message));
                }
            }
            catch (Exception e)
            {
                // 직접 Close해서 소켓이 닫힌 경우에도 여기로 온다. 그때는 이미 닫혀 있어 아무 일도 하지 않는다.
                Close($"수신 중 오류: {e.Message}");
            }
        }

        // count byte를 다 읽으면 true, 그 전에 상대가 연결을 닫으면 false.
        private static bool ReadExactly(NetworkStream s, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = s.Read(buffer, offset, count - offset);
                if (read == 0)
                {
                    return false;
                }
                offset += read;
            }
            return true;
        }

        // 결과를 기다리지 않는 Task의 예외가 처리되지 않은 예외로 남지 않게 한다.
        private static void ObserveException(Task task)
        {
            task.ContinueWith(t => { _ = t.Exception; },
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        }
    }
}
