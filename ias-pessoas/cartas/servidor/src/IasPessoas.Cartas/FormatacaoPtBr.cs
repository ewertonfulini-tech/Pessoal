using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace IasPessoas.Cartas
{
    /// <summary>
    /// Formatação usada nas cartas. Implementação única: a interface exibe o que o servidor devolve.
    /// Não depende da cultura do servidor (o sandbox pode estar em en-US).
    /// </summary>
    public static class FormatacaoPtBr
    {
        private static readonly string[] Meses =
        {
            "janeiro", "fevereiro", "março", "abril", "maio", "junho",
            "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"
        };

        private static readonly string[] Unidades =
        {
            "zero", "um", "dois", "três", "quatro", "cinco", "seis", "sete", "oito", "nove",
            "dez", "onze", "doze", "treze", "quatorze", "quinze", "dezesseis", "dezessete", "dezoito", "dezenove"
        };

        private static readonly string[] Dezenas =
        {
            "", "", "vinte", "trinta", "quarenta", "cinquenta", "sessenta", "setenta", "oitenta", "noventa"
        };

        private static readonly string[] Centenas =
        {
            "", "cento", "duzentos", "trezentos", "quatrocentos", "quinhentos",
            "seiscentos", "setecentos", "oitocentos", "novecentos"
        };

        // Escalas: singular, plural. Índice 1 = mil (sem "um" antes: "mil", não "um mil").
        private static readonly string[,] Escalas =
        {
            { "", "" }, { "mil", "mil" }, { "milhão", "milhões" }, { "bilhão", "bilhões" }
        };

        public const decimal ValorMaximo = 999999999999.99m;

        /// <summary>1 de fevereiro de 2027. A data deve ser "somente data" (sem fuso).</summary>
        public static string DataPorExtenso(DataSomente data)
        {
            return data.Dia.ToString(CultureInfo.InvariantCulture) + " de " + Meses[data.Mes - 1] + " de " +
                   data.Ano.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>02/2027.</summary>
        public static string Competencia(DataSomente data)
        {
            return data.Mes.ToString("00", CultureInfo.InvariantCulture) + "/" +
                   data.Ano.ToString("0000", CultureInfo.InvariantCulture);
        }

        /// <summary>R$ 10.500,00 (sempre duas casas, arredondamento comercial).</summary>
        public static string Moeda(decimal valor)
        {
            var arredondado = Math.Round(valor, 2, MidpointRounding.AwayFromZero);
            var sinal = arredondado < 0 ? "-" : "";
            var absoluto = Math.Abs(arredondado);
            var inteiro = decimal.Truncate(absoluto);
            var centavos = (int)((absoluto - inteiro) * 100m);
            var digitos = inteiro.ToString("0", CultureInfo.InvariantCulture);
            var sb = new StringBuilder();
            for (var i = 0; i < digitos.Length; i++)
            {
                if (i > 0 && (digitos.Length - i) % 3 == 0) sb.Append('.');
                sb.Append(digitos[i]);
            }
            return sinal + "R$ " + sb + "," + centavos.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>20%, 12,5%, 7,25% — vírgula decimal, sem zeros à direita.</summary>
        public static string Percentual(decimal pontosPercentuais)
        {
            var arredondado = Math.Round(pontosPercentuais, 4, MidpointRounding.AwayFromZero);
            var texto = arredondado.ToString("0.####", CultureInfo.InvariantCulture).Replace('.', ',');
            return texto + "%";
        }

        /// <summary>"dez mil e quinhentos reais", "um real e um centavo", "um milhão de reais".</summary>
        public static string MoedaPorExtenso(decimal valor)
        {
            var arredondado = Math.Round(valor, 2, MidpointRounding.AwayFromZero);
            if (arredondado < 0) throw new ArgumentOutOfRangeException(nameof(valor), "Valor negativo não é aceito na carta.");
            if (arredondado > ValorMaximo) throw new ArgumentOutOfRangeException(nameof(valor), "Valor acima do limite suportado.");

            var reais = (long)decimal.Truncate(arredondado);
            var centavos = (int)((arredondado - reais) * 100m);

            if (reais == 0 && centavos == 0) return "zero real";

            var partes = new List<string>();
            if (reais > 0)
            {
                var texto = InteiroPorExtenso(reais);
                // "de" quando o valor termina em milhão/bilhão exatos: "um milhão de reais".
                var de = reais >= 1000000 && reais % 1000000 == 0 ? " de" : "";
                partes.Add(texto + de + (reais == 1 ? " real" : " reais"));
            }
            if (centavos > 0)
            {
                partes.Add(InteiroPorExtenso(centavos) + (centavos == 1 ? " centavo" : " centavos"));
            }
            return string.Join(" e ", partes);
        }

        internal static string InteiroPorExtenso(long numero)
        {
            if (numero == 0) return Unidades[0];
            if (numero < 0 || numero > 999999999999L) throw new ArgumentOutOfRangeException(nameof(numero));

            var grupos = new List<int>();
            var n = numero;
            while (n > 0)
            {
                grupos.Add((int)(n % 1000));
                n /= 1000;
            }

            // Monta do grupo mais alto para o mais baixo.
            var segmentos = new List<KeyValuePair<int, string>>(); // valor do grupo, texto
            for (var i = grupos.Count - 1; i >= 0; i--)
            {
                var g = grupos[i];
                if (g == 0) continue;
                string texto;
                if (i == 0) texto = Centena(g);
                else if (i == 1) texto = g == 1 ? "mil" : Centena(g) + " mil";
                else texto = Centena(g) + " " + (g == 1 ? Escalas[i, 0] : Escalas[i, 1]);
                segmentos.Add(new KeyValuePair<int, string>(g, texto));
            }

            var sb = new StringBuilder(segmentos[0].Value);
            for (var k = 1; k < segmentos.Count; k++)
            {
                var g = segmentos[k].Key;
                // Norma usual: "e" antes do último grupo quando ele é menor que 100 ou centena exata;
                // caso contrário, vírgula ("um milhão, duzentos e trinta mil").
                var ultimo = k == segmentos.Count - 1;
                var usaE = ultimo && (g < 100 || g % 100 == 0);
                sb.Append(usaE ? " e " : ", ").Append(segmentos[k].Value);
            }
            return sb.ToString();
        }

        private static string Centena(int n)
        {
            if (n == 100) return "cem";
            var c = n / 100;
            var resto = n % 100;
            var partes = new List<string>();
            if (c > 0) partes.Add(Centenas[c]);
            if (resto > 0)
            {
                if (resto < 20) partes.Add(Unidades[resto]);
                else
                {
                    var d = resto / 10;
                    var u = resto % 10;
                    partes.Add(u == 0 ? Dezenas[d] : Dezenas[d] + " e " + Unidades[u]);
                }
            }
            return string.Join(" e ", partes);
        }
    }

    /// <summary>
    /// Data sem horário e sem fuso. Evita o deslocamento de um dia que ocorre quando uma coluna
    /// "Local do usuário" é lida em UTC.
    /// </summary>
    public struct DataSomente : IEquatable<DataSomente>, IComparable<DataSomente>
    {
        public int Ano { get; }
        public int Mes { get; }
        public int Dia { get; }

        public DataSomente(int ano, int mes, int dia)
        {
            // Valida via DateTime (lança ArgumentOutOfRangeException se inválida).
            var d = new DateTime(ano, mes, dia);
            Ano = d.Year; Mes = d.Month; Dia = d.Day;
        }

        /// <summary>Formato AAAA-MM-DD, estrito.</summary>
        public static bool TentarLer(string texto, out DataSomente data)
        {
            data = default(DataSomente);
            DateTime d;
            if (texto == null || texto.Length != 10) return false;
            if (!DateTime.TryParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return false;
            data = new DataSomente(d.Year, d.Month, d.Day);
            return true;
        }

        /// <summary>
        /// Converte o valor lido do Dataverse. Para coluna "Somente data" o SDK devolve meia-noite
        /// com Kind Unspecified/Utc e a parte de data é a correta. Para coluna "Local do usuário",
        /// o valor vem em UTC e precisa ser levado ao fuso do negócio antes de tirar a data.
        /// </summary>
        public static DataSomente DeDataverse(DateTime valor, bool colunaSomenteData, TimeZoneInfo fusoNegocio)
        {
            if (colunaSomenteData) return new DataSomente(valor.Year, valor.Month, valor.Day);
            var utc = valor.Kind == DateTimeKind.Utc ? valor : DateTime.SpecifyKind(valor, DateTimeKind.Utc);
            var local = TimeZoneInfo.ConvertTimeFromUtc(utc, fusoNegocio);
            return new DataSomente(local.Year, local.Month, local.Day);
        }

        public string ParaIso()
        {
            return Ano.ToString("0000", CultureInfo.InvariantCulture) + "-" + Mes.ToString("00", CultureInfo.InvariantCulture) +
                   "-" + Dia.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>Meia-noite sem fuso, para gravar em coluna "Somente data".</summary>
        public DateTime ParaDataverse() { return new DateTime(Ano, Mes, Dia, 0, 0, 0, DateTimeKind.Unspecified); }

        public bool Equals(DataSomente outra) { return Ano == outra.Ano && Mes == outra.Mes && Dia == outra.Dia; }
        public override bool Equals(object obj) { return obj is DataSomente && Equals((DataSomente)obj); }
        public override int GetHashCode() { return Ano * 10000 + Mes * 100 + Dia; }
        public int CompareTo(DataSomente outra) { return GetHashCode().CompareTo(outra.GetHashCode()); }
        public override string ToString() { return ParaIso(); }
    }
}
