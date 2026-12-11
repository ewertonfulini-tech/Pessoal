using System;
using Microsoft.Xrm.Sdk;

namespace IasPessoas.Cartas
{
    /// <summary>Leitura tolerante a tipos (Money/decimal, lookup/texto), sem inventar valores.</summary>
    internal static class LeituraValores
    {
        public static object Bruto(Entity e, string coluna)
        {
            if (e == null || string.IsNullOrWhiteSpace(coluna) || !e.Attributes.Contains(coluna)) return null;
            return e[coluna];
        }

        public static decimal? Decimal(Entity e, string coluna)
        {
            var v = Bruto(e, coluna);
            if (v == null) return null;
            if (v is Money) return ((Money)v).Value;
            if (v is decimal) return (decimal)v;
            if (v is double) return (decimal)(double)v;
            if (v is int) return (int)v;
            throw new ErroConfiguracao("Coluna '" + coluna + "' não é numérica (" + v.GetType().Name + ").");
        }

        public static int? Opcao(Entity e, string coluna)
        {
            var v = Bruto(e, coluna);
            if (v == null) return null;
            if (v is OptionSetValue) return ((OptionSetValue)v).Value;
            if (v is int) return (int)v;
            throw new ErroConfiguracao("Coluna '" + coluna + "' não é de escolha (" + v.GetType().Name + ").");
        }

        /// <summary>Valor de situação/tipo como texto: rótulo de coluna de texto ou número da opção.</summary>
        public static string Rotulo(Entity e, string coluna)
        {
            var v = Bruto(e, coluna);
            if (v == null) return null;
            if (v is string) return ((string)v).Trim();
            if (v is OptionSetValue) return ((OptionSetValue)v).Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v is int) return ((int)v).ToString(System.Globalization.CultureInfo.InvariantCulture);
            throw new ErroConfiguracao("Coluna '" + coluna + "' não é texto nem escolha (" + v.GetType().Name + ").");
        }

        public static DateTime? Data(Entity e, string coluna)
        {
            var v = Bruto(e, coluna);
            if (v == null) return null;
            if (v is DateTime) return (DateTime)v;
            throw new ErroConfiguracao("Coluna '" + coluna + "' não é data (" + v.GetType().Name + ").");
        }

        public static string Texto(Entity e, string coluna)
        {
            var v = Bruto(e, coluna);
            if (v == null) return null;
            if (v is string) return (string)v;
            if (v is EntityReference) return ((EntityReference)v).Id.ToString("D");
            if (v is Guid) return ((Guid)v).ToString("D");
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        public static EntityReference Referencia(Entity e, string coluna)
        {
            return Bruto(e, coluna) as EntityReference;
        }

        /// <summary>
        /// Nome do registro referenciado lido no momento da aprovação (a carta guarda o texto,
        /// por isso renomear o cargo depois não altera cartas anteriores).
        /// </summary>
        public static string NomeDe(IOrganizationService servico, EntityReference r, string colunaNome)
        {
            if (r == null) return null;
            var e = servico.Retrieve(r.LogicalName, r.Id, new Microsoft.Xrm.Sdk.Query.ColumnSet(colunaNome));
            return Texto(e, colunaNome);
        }
    }
}
