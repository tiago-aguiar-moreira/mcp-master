using System.Diagnostics;

namespace McpMaster.Api.Telemetry;

/// <summary>
/// Esvazia o evento de exceção que o Npgsql grava na atividade de um comando que falha. O texto da exceção do Postgres
/// (<c>Where</c>) pode citar o que foi enviado ao banco (ex.: argumentos e resposta de uma tool), e o exportador do Azure Monitor transforma o
/// evento numa linha de AppExceptions, mesmo quando o erro é tratado. Sem mensagem, o exportador (1.8.3)
/// descarta o evento. A dependência continua com o status de erro e o SQLSTATE.
/// </summary>
public static class NpgsqlExceptionRedaction
{
    private static int _registered;

    /// <summary>Registra o ouvinte uma única vez por processo.</summary>
    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 1)
            return;

        ActivitySource.AddActivityListener(new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            // As tags definidas aqui têm prioridade sobre as que o AddException preencheria com a exceção.
            ExceptionRecorder = (Activity _, Exception _, ref TagList tags) =>
            {
                tags.Add("exception.message", "");
                tags.Add("exception.stacktrace", "");
            },
        });
    }
}
