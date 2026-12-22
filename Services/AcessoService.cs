using System.Net;
using System.Net.Http;
using System.Net.Mail;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Imob.Services
{
    public sealed class SolicitacaoAcesso
    {
        public string Nome { get; set; }
        public string Email { get; set; }
        public string Login { get; set; }
        public string Telefone { get; set; }
        public string Descricao { get; set; }

        public string Validar()
        {
            if (string.IsNullOrWhiteSpace(Nome) || Nome.Length > 150) return "Informe o nome (até 150 caracteres).";
            if (string.IsNullOrWhiteSpace(Email) || Email.Length > 254 || !EmailValido(Email)) return "Informe um e-mail válido (até 254 caracteres).";
            if (string.IsNullOrWhiteSpace(Login) || Login.Length > 100) return "Informe o login (até 100 caracteres).";
            if (Telefone?.Length > 30) return "O telefone deve ter até 30 caracteres.";
            if (Descricao?.Length > 2000) return "A descrição deve ter até 2000 caracteres.";
            return null;
        }

        private static bool EmailValido(string email)
        {
            return MailAddress.TryCreate(email, out var endereco) && endereco.Address == email && !email.Contains(' ');
        }
    }

    public static class AcessoService
    {
        public static string ValidarSenha(string atual, string nova, string confirmacao)
        {
            if (string.IsNullOrEmpty(atual)) return "Informe a senha atual.";
            if (nova == null || nova.Length < 8 || nova.Length > 20 ||
                !nova.Any(char.IsUpper) || !nova.Any(char.IsLower) || !nova.Any(char.IsDigit) ||
                !nova.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)))
                return "A nova senha deve ter de 8 a 20 caracteres, incluindo maiúscula, minúscula, número e caractere especial.";
            if (nova != confirmacao) return "A confirmação não corresponde à nova senha.";
            return null;
        }

        public static async Task<string> SolicitarAsync(HttpClient client, SolicitacaoAcesso dados, bool criacao)
        {
            var validacao = dados.Validar();
            if (validacao != null) return validacao;
            var rota = criacao ? "Chamado/SolicitarCriacaoUsuario" : "Chamado/SolicitarRecuperacaoSenha";
            return await EnviarAsync(client, rota, dados, HttpStatusCode.Accepted, false);
        }

        public static async Task<string> AlterarSenhaAsync(HttpClient client, string atual, string nova, string confirmacao)
        {
            var validacao = ValidarSenha(atual, nova, confirmacao);
            if (validacao != null) return validacao;
            return await EnviarAsync(client, "Usuario/AlterarMinhaSenha", new { senhaAtual = atual, novaSenha = nova }, HttpStatusCode.NoContent, true);
        }

        private static async Task<string> EnviarAsync(HttpClient client, string rota, object dados, HttpStatusCode sucesso, bool senha)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, rota);
            request.Content = new StringContent(JsonConvert.SerializeObject(dados, new JsonSerializerSettings
            {
                ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
                NullValueHandling = NullValueHandling.Ignore
            }), Encoding.UTF8, "application/json");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                using var response = await client.SendAsync(request, timeout.Token);
                if (response.StatusCode == sucesso) return null;
                if (!senha && (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.UnprocessableEntity))
                    return ErrosValidacao(await response.Content.ReadAsStringAsync(timeout.Token));
                return response.StatusCode switch
                {
                    HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                        "Não foi possível alterar a senha. Confira a senha atual e as regras da nova senha.",
                    HttpStatusCode.Unauthorized => senha ? "Sessão expirada ou senha atual incorreta. Confira os dados ou entre novamente." : "Não foi possível enviar a solicitação.",
                    HttpStatusCode.Forbidden => senha ? "Você não tem permissão para alterar a senha." : "Não foi possível enviar a solicitação.",
                    HttpStatusCode.TooManyRequests => "Muitas tentativas. Aguarde antes de tentar novamente.",
                    _ => $"Serviço indisponível ou resposta inesperada (HTTP {(int)response.StatusCode}). " + ResultadoIncerto(senha)
                };
            }
            catch (HttpRequestException)
            {
                return "Não foi possível conectar à API. " + ResultadoIncerto(senha);
            }
            catch (OperationCanceledException)
            {
                return "O tempo limite foi excedido. " + ResultadoIncerto(senha);
            }
        }

        private static string ResultadoIncerto(bool senha) => senha
            ? "A senha pode ter sido alterada. Confirme antes de tentar novamente."
            : "A solicitação pode ter sido recebida; confirme com o administrador antes de reenviar.";

        private static string ErrosValidacao(string corpo)
        {
            const string mensagem = "A API rejeitou os dados. Confira os campos informados.";
            try
            {
                var erros = JObject.Parse(corpo)["errors"] as JObject;
                if (erros == null) return mensagem;
                var detalhes = erros.Properties()
                    .SelectMany(p => p.Value is JArray lista ? lista.Where(v => v.Type == JTokenType.String).Select(v => v.Value<string>()) : Enumerable.Empty<string>())
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Take(8).Select(s => s.Length > 250 ? s.Substring(0, 250) : s);
                var texto = string.Join("\n", detalhes);
                return string.IsNullOrEmpty(texto) ? mensagem : mensagem + "\n" + texto;
            }
            catch (JsonException) { return mensagem; }
        }
    }
}
