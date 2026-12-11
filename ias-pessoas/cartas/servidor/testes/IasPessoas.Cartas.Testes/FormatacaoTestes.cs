using System;
using Xunit;

namespace IasPessoas.Cartas.Testes
{
    public class FormatacaoTestes
    {
        [Theory]
        [InlineData("0.01", "um centavo")]
        [InlineData("0.50", "cinquenta centavos")]
        [InlineData("1", "um real")]
        [InlineData("1.01", "um real e um centavo")]
        [InlineData("2", "dois reais")]
        [InlineData("15", "quinze reais")]
        [InlineData("21", "vinte e um reais")]
        [InlineData("100", "cem reais")]
        [InlineData("101", "cento e um reais")]
        [InlineData("999", "novecentos e noventa e nove reais")]
        [InlineData("1000", "mil reais")]
        [InlineData("1001", "mil e um reais")]
        [InlineData("1200", "mil e duzentos reais")]
        [InlineData("1234", "mil, duzentos e trinta e quatro reais")]
        [InlineData("10500", "dez mil e quinhentos reais")]
        [InlineData("10500.00", "dez mil e quinhentos reais")]
        [InlineData("7854.62", "sete mil, oitocentos e cinquenta e quatro reais e sessenta e dois centavos")]
        [InlineData("100000", "cem mil reais")]
        [InlineData("1000000", "um milhão de reais")]
        [InlineData("2000000", "dois milhões de reais")]
        [InlineData("1500000", "um milhão e quinhentos mil reais")]
        [InlineData("1000001", "um milhão e um reais")]
        [InlineData("2345678.90", "dois milhões, trezentos e quarenta e cinco mil, seiscentos e setenta e oito reais e noventa centavos")]
        [InlineData("98183.28", "noventa e oito mil, cento e oitenta e três reais e vinte e oito centavos")]
        public void Valor_por_extenso(string valor, string esperado)
        {
            Assert.Equal(esperado, FormatacaoPtBr.MoedaPorExtenso(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Fact]
        public void Extenso_arredonda_para_centavos_e_recusa_negativo()
        {
            Assert.Equal("um real", FormatacaoPtBr.MoedaPorExtenso(0.995m));
            Assert.Throws<ArgumentOutOfRangeException>(() => FormatacaoPtBr.MoedaPorExtenso(-1m));
        }

        [Theory]
        [InlineData("10500", "R$ 10.500,00")]
        [InlineData("0.5", "R$ 0,50")]
        [InlineData("6545552.04", "R$ 6.545.552,04")]
        [InlineData("999.995", "R$ 1.000,00")]
        [InlineData("123", "R$ 123,00")]
        public void Moeda(string valor, string esperado)
        {
            Assert.Equal(esperado, FormatacaoPtBr.Moeda(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Fact]
        public void Datas_e_competencia()
        {
            Assert.Equal("1 de fevereiro de 2027", FormatacaoPtBr.DataPorExtenso(new DataSomente(2027, 2, 1)));
            Assert.Equal("31 de dezembro de 2026", FormatacaoPtBr.DataPorExtenso(new DataSomente(2026, 12, 31)));
            Assert.Equal("1 de março de 2027", FormatacaoPtBr.DataPorExtenso(new DataSomente(2027, 3, 1)));
            Assert.Equal("02/2027", FormatacaoPtBr.Competencia(new DataSomente(2027, 2, 1)));
        }

        [Theory]
        [InlineData("20", "20%")]
        [InlineData("12.5", "12,5%")]
        [InlineData("7.25", "7,25%")]
        public void Percentual(string valor, string esperado)
        {
            Assert.Equal(esperado, FormatacaoPtBr.Percentual(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Fact]
        public void Coluna_somente_data_nao_desloca_dia()
        {
            var meiaNoite = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
            Assert.Equal(new DataSomente(2027, 2, 1), DataSomente.DeDataverse(meiaNoite, true, Fuso()));
        }

        [Fact]
        public void Coluna_local_do_usuario_converte_para_fuso_de_sao_paulo()
        {
            // 01/02/2027 00:00 em São Paulo (UTC-3) é gravado como 03:00 UTC.
            Assert.Equal(new DataSomente(2027, 2, 1), DataSomente.DeDataverse(new DateTime(2027, 2, 1, 3, 0, 0, DateTimeKind.Utc), false, Fuso()));
            // Ler a mesma coluna sem conversão daria o dia certo só por acaso; 02:00 UTC ainda é 31/01 local.
            Assert.Equal(new DataSomente(2027, 1, 31), DataSomente.DeDataverse(new DateTime(2027, 2, 1, 2, 0, 0, DateTimeKind.Utc), false, Fuso()));
        }

        [Theory]
        [InlineData("2027-02-01", true)]
        [InlineData("2027-02-30", false)]
        [InlineData("01/02/2027", false)]
        [InlineData("2027-2-1", false)]
        [InlineData(null, false)]
        public void Leitura_estrita_de_data(string texto, bool valido)
        {
            DataSomente d;
            Assert.Equal(valido, DataSomente.TentarLer(texto, out d));
        }

        private static TimeZoneInfo Fuso() { return TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"); }
    }
}
