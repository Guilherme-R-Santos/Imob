using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;

namespace Imob.Services
{
    public enum ResultadoVersao { AtualizacaoDisponivel, SemAtualizacao, Indisponivel }

    public static class VersaoService
    {
        public static async Task<ResultadoVersao> VerificarAsync(HttpClient client, Version local, TimeSpan timeout)
        {
            using var cancelamento = new CancellationTokenSource(timeout);
            try
            {
                using var response = await client.GetAsync("VersaoImob/Atual", cancelamento.Token);
                if (response.StatusCode != HttpStatusCode.OK) return ResultadoVersao.Indisponivel;
                var corpo = await response.Content.ReadAsStringAsync(cancelamento.Token);
                var objeto = JObject.Parse(corpo);
                var valor = objeto["versao"];
                if (valor?.Type != JTokenType.String || !TentarLerVersao((string)valor, out var publicada))
                    return ResultadoVersao.Indisponivel;
                return publicada > local ? ResultadoVersao.AtualizacaoDisponivel : ResultadoVersao.SemAtualizacao;
            }
            catch (HttpRequestException) { return ResultadoVersao.Indisponivel; }
            catch (OperationCanceledException) { return ResultadoVersao.Indisponivel; }
            catch (JsonException) { return ResultadoVersao.Indisponivel; }
        }

        public static Version VersaoExecutavel()
        {
            var versao = Assembly.GetEntryAssembly()?.GetName().Version
                ?? throw new InvalidOperationException("Versão do executável não encontrada.");
            return new Version(versao.Major, versao.Minor, versao.Build);
        }

        private static bool TentarLerVersao(string texto, out Version versao)
        {
            versao = null;
            return texto != null && Regex.IsMatch(texto, @"^[0-9]+\.[0-9]+\.[0-9]+$") &&
                   Version.TryParse(texto, out versao) && versao.Revision == -1;
        }
    }
}
