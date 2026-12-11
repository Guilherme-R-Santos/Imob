using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Imob.Services
{
    public sealed class ResultadoCriacao
    {
        public int Id { get; init; }
        public string Aviso { get; init; }
    }

    public sealed class CriacaoPendenteException : Exception
    {
        internal string Caminho { get; }
        internal Guid Chave { get; }
        public bool PodeLiberar => Caminho != null;
        internal CriacaoPendenteException(string mensagem, string caminho = null, Guid chave = default) : base(mensagem)
        {
            Caminho = caminho;
            Chave = chave;
        }
    }

    public static class CriacaoIdempotente
    {
        private sealed class Tentativa
        {
            public Guid Chave { get; set; }
            public string Resumo { get; set; }
        }

        public static async Task<ResultadoCriacao> EnviarAsync(HttpClient cliente, string rota, int usuarioId, string json)
        {
            if (cliente.BaseAddress == null) throw new InvalidOperationException("Endereço da API não configurado.");
            if (usuarioId <= 0) throw new InvalidOperationException("Usuário da solicitação não identificado.");
            var escopo = Hash($"{cliente.BaseAddress.AbsoluteUri}|{usuarioId}|{rota}");
            var diretorio = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Imob", "CriacoesPendentes");
            Directory.CreateDirectory(diretorio);
            var caminho = Path.Combine(diretorio, escopo + ".json");
            using var exclusao = new FileStream(Path.Combine(diretorio, escopo + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var resumo = Hash(json);
            Tentativa tentativa;
            bool primeiraTentativa = false;
            try
            {
                using var arquivo = new FileStream(caminho, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                primeiraTentativa = true;
                tentativa = new Tentativa { Chave = Guid.NewGuid(), Resumo = resumo };
                using var escritor = new StreamWriter(arquivo, new UTF8Encoding(false));
                escritor.Write(JsonConvert.SerializeObject(tentativa));
            }
            catch (IOException) when (File.Exists(caminho))
            {
                var conteudo = File.ReadAllText(caminho);
                tentativa = JsonConvert.DeserializeObject<Tentativa>(conteudo);
                if (tentativa == null || tentativa.Chave == Guid.Empty || string.IsNullOrWhiteSpace(tentativa.Resumo))
                    throw new InvalidOperationException("O registro de criação pendente está inválido. Consulte o suporte antes de reenviar.");
            }

            if (tentativa.Resumo != resumo)
                throw new CriacaoPendenteException($"Existe uma criação anterior com resultado não confirmado e dados diferentes. Não é seguro iniciar outra solicitação. Consulte os registros e o suporte antes de continuar. Chave: {tentativa.Chave}", caminho, tentativa.Chave);

            using var requisicao = new HttpRequestMessage(HttpMethod.Post, rota);
            requisicao.Headers.Add("Idempotency-Key", tentativa.Chave.ToString());
            requisicao.Content = new StringContent(json, Encoding.UTF8, "application/json");
            HttpResponseMessage resposta;
            try { resposta = await cliente.SendAsync(requisicao); }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException)
            {
                throw new CriacaoPendenteException($"Não foi possível confirmar a criação: {ex.Message}\nConsulte os registros antes de reenviar. Chave: {tentativa.Chave}", caminho, tentativa.Chave);
            }
            using var respostaDescartavel = resposta;
            string corpo;
            try { corpo = await resposta.Content.ReadAsStringAsync(); }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException)
            {
                throw new CriacaoPendenteException($"Não foi possível ler a resposta da criação: {ex.Message}\nConsulte os registros antes de reenviar. Chave: {tentativa.Chave}", caminho, tentativa.Chave);
            }
            if (!resposta.IsSuccessStatusCode)
            {
                bool rejeicaoDefinitiva = primeiraTentativa && (resposta.StatusCode == HttpStatusCode.BadRequest || resposta.StatusCode == HttpStatusCode.Unauthorized ||
                    resposta.StatusCode == HttpStatusCode.Forbidden || resposta.StatusCode == HttpStatusCode.UnsupportedMediaType ||
                    resposta.StatusCode == HttpStatusCode.UnprocessableEntity);
                if (rejeicaoDefinitiva) Remover(caminho, tentativa.Chave);
                throw new CriacaoPendenteException($"A API retornou {(int)resposta.StatusCode}: {corpo}\n{(rejeicaoDefinitiva ? "A solicitação foi rejeitada." : "Consulte os registros antes de uma nova criação.")} Chave: {tentativa.Chave}", rejeicaoDefinitiva ? null : caminho, tentativa.Chave);
            }

            JObject objeto;
            try { objeto = JObject.Parse(corpo); }
            catch (JsonException ex) { throw new CriacaoPendenteException($"A API retornou uma resposta inválida após o envio. Consulte os registros antes de continuar. Chave: {tentativa.Chave}. {ex.Message}", caminho, tentativa.Chave); }
            var token = objeto.SelectToken("id") ?? objeto.SelectToken("Id") ?? objeto.SelectToken("cobranca.id") ?? objeto.SelectToken("cobranca.Id") ?? objeto.SelectToken("data.id") ?? objeto.SelectToken("data.Id");
            if (token == null || !int.TryParse(token.ToString(), out var id) || id <= 0)
                throw new CriacaoPendenteException($"A API não informou o identificador criado. Consulte os registros antes de continuar. Chave: {tentativa.Chave}.", caminho, tentativa.Chave);
            try { Remover(caminho, tentativa.Chave); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is JsonException)
            {
                throw new CriacaoPendenteException($"A API confirmou a criação do registro {id}, mas não foi possível limpar a tentativa local: {ex.Message}. Não crie novamente. Chave: {tentativa.Chave}", caminho, tentativa.Chave);
            }
            var mensagem = objeto.Value<string>("mensagem");
            var detalhes = objeto.Value<string>("detalhes");
            return new ResultadoCriacao
            {
                Id = id,
                Aviso = resposta.StatusCode == HttpStatusCode.Created && !string.IsNullOrWhiteSpace(mensagem)
                    ? $"{mensagem}{(string.IsNullOrWhiteSpace(detalhes) ? string.Empty : "\n" + detalhes)}" : null
            };
        }

        public static void LiberarAposConferencia(CriacaoPendenteException erro)
        {
            if (!erro.PodeLiberar) throw new InvalidOperationException("Não há criação pendente para liberar.");
            using var exclusao = new FileStream(Path.ChangeExtension(erro.Caminho, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            Remover(erro.Caminho, erro.Chave);
        }

        private static string Hash(string valor) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));

        private static void Remover(string caminho, Guid chave)
        {
            var tentativa = JsonConvert.DeserializeObject<Tentativa>(File.ReadAllText(caminho));
            if (tentativa?.Chave != chave) throw new InvalidOperationException("O registro da tentativa foi alterado; consulte o suporte.");
            File.Delete(caminho);
        }
    }
}
