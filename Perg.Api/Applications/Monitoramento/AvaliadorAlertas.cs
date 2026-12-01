using Perg.Api.Applications.Services;

namespace Perg.Api.Applications.Monitoramento
{
    // A cada minuto confere as regras de alerta: abre o que apareceu, atualiza o que continua e resolve o que normalizou
    public class AvaliadorAlertas : BackgroundService
    {
        private static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(1);
        private readonly IServiceScopeFactory _escopos;
        private readonly ILogger<AvaliadorAlertas> _logger;

        public AvaliadorAlertas(IServiceScopeFactory escopos, ILogger<AvaliadorAlertas> logger)
        {
            _escopos = escopos;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Espera a API subir e juntar um pouco de métrica antes da primeira avaliação
            try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
            catch (TaskCanceledException) { return; }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using IServiceScope escopo = _escopos.CreateScope();
                    escopo.ServiceProvider.GetRequiredService<AlertaService>().Avaliar();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Falha ao avaliar os alertas.");
                }

                try { await Task.Delay(Intervalo, stoppingToken); }
                catch (TaskCanceledException) { break; }
            }
        }
    }
}
