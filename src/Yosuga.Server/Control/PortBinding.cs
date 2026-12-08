using System.Net.Sockets;
using Microsoft.AspNetCore.Connections;

namespace Yosuga.Server.Control;

/// <summary>Kestrel の待受失敗を、仕様の固定コード <c>PORT_IN_USE</c> へ変換する。</summary>
public static class PortBinding
{
    /// <summary>
    /// <paramref name="app"/> を実行する。設定したポートを別のプロセスが使用中、または Windows が予約している
    /// （除外ポート範囲）ために待受できない場合は <c>PORT_IN_USE</c> で失敗する。
    /// </summary>
    public static void Run(WebApplication app)
    {
        try { app.Run(); }
        catch (Exception error) when (IsUnavailable(error))
        {
            throw new InvalidOperationException("PORT_IN_USE", error);
        }
    }

    public static bool IsUnavailable(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is AddressInUseException) return true;
            if (current is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse or SocketError.AccessDenied })
                return true;
        }
        return false;
    }
}
