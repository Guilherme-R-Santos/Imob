using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Imob.Views
{
    internal sealed class ValidacaoModal
    {
        private readonly FrameworkElement modal;
        private readonly bool edicao;
        private readonly Dictionary<Control, TextBlock> campos = new();
        private readonly Dictionary<Control, bool> preenchidos = new();
        private readonly Dictionary<Control, Adorner> marcacoes = new();

        public ValidacaoModal(FrameworkElement modal, bool edicao, params (Control Campo, string Rotulo)[] definicoes)
        {
            this.modal = modal;
            this.edicao = edicao;
            var rotulos = Descendentes(modal).OfType<TextBlock>().ToArray();
            foreach (var (campo, nome) in definicoes)
            {
                var rotulo = rotulos.Single(r => r.Text.TrimEnd('*') == nome);
                if (!rotulo.Text.EndsWith("*", StringComparison.Ordinal)) rotulo.Text += "*";
                campos.Add(campo, rotulo);
                if (campo is TextBox texto) texto.TextChanged += (_, _) => Atualizar(campo);
                else if (campo is ComboBox combo) { combo.SelectionChanged += (_, _) => Atualizar(campo); combo.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => Atualizar(campo))); }
                else if (campo is DatePicker data) data.SelectedDateChanged += (_, _) => Atualizar(campo);
                else throw new InvalidOperationException("Tipo de campo obrigatório não suportado.");
            }
            modal.IsVisibleChanged += (_, _) =>
            {
                if (modal.IsVisible) foreach (var campo in campos.Keys) preenchidos[campo] = !Vazio(campo);
                else { foreach (var campo in campos.Keys) Limpar(campo); preenchidos.Clear(); }
            };
        }

        private static IEnumerable<DependencyObject> Descendentes(DependencyObject raiz)
        {
            foreach (var filho in LogicalTreeHelper.GetChildren(raiz).OfType<DependencyObject>())
            {
                yield return filho;
                foreach (var descendente in Descendentes(filho)) yield return descendente;
            }
        }

        private static bool Vazio(Control campo) => campo switch
        {
            ComboBox combo => combo.SelectedItem == null,
            TextBox texto => string.IsNullOrWhiteSpace(texto.Text),
            DatePicker data => !data.SelectedDate.HasValue,
            _ => throw new InvalidOperationException("Tipo de campo obrigatório não suportado.")
        };

        public void DefinirObrigatorio(Control campo, bool obrigatorio)
        {
            var rotulo = campos[campo];
            rotulo.Text = rotulo.Text.TrimEnd('*') + (obrigatorio ? "*" : "");
            if (!obrigatorio) Limpar(campo);
        }

        private void Atualizar(Control campo)
        {
            if (!modal.IsVisible || Vazio(campo)) return;
            preenchidos[campo] = true;
            Limpar(campo);
        }

        public bool Validar(params Control[] ignorados)
        {
            bool valido = true;
            foreach (var campo in campos.Keys)
            {
                if (ignorados.Contains(campo)) { Limpar(campo); continue; }
                if (Vazio(campo) && (!edicao || preenchidos.GetValueOrDefault(campo)))
                {
                    valido = false;
                    Sinalizar(campo);
                }
                else Limpar(campo);
            }
            return valido;
        }

        private void Sinalizar(Control campo)
        {
            if (marcacoes.ContainsKey(campo)) return;
            var camada = AdornerLayer.GetAdornerLayer(campo) ?? throw new InvalidOperationException("Não foi possível sinalizar o campo obrigatório.");
            var contorno = new ContornoErro(campo);
            camada.Add(contorno);
            marcacoes.Add(campo, contorno);
            campos[campo].SetCurrentValue(TextBlock.ForegroundProperty, Brushes.Firebrick);
        }

        private void Limpar(Control campo)
        {
            if (!marcacoes.Remove(campo, out var adorno)) return;
            AdornerLayer.GetAdornerLayer(campo)?.Remove(adorno);
            campos[campo].ClearValue(TextBlock.ForegroundProperty);
        }

        private sealed class ContornoErro : Adorner
        {
            public ContornoErro(UIElement elemento) : base(elemento) { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext dc)
            {
                var area = new Rect(1, 1, Math.Max(0, AdornedElement.RenderSize.Width - 2), Math.Max(0, AdornedElement.RenderSize.Height - 2));
                dc.DrawRoundedRectangle(null, new Pen(Brushes.Firebrick, 2), area, 5, 5);
            }
        }
    }
}
