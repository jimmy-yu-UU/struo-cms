// src/Struo.Infrastructure/Query/SortExpressionFactory.cs
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using SqlSugar;

namespace Struo.Infrastructure.Query;

/// <summary>One to-one relation hop: the target entity, its PK property, and the FK property on the previous entity.</summary>
internal sealed record SortHop(Type Target, string IdProperty, string FkOnPrevious);

/// <summary>A translatable leaf of a relation path: the target's translation entity, its key and locale columns, the field and the locale.</summary>
internal sealed record TranslatedLeaf(Type TranslationType, string FkProperty, string LocaleProperty, string FieldProperty, string Locale);

/// <summary>
/// Builds the typed sort-key lambdas SqlSugar renders into ORDER BY. A plain column is
/// <c>it =&gt; (object)it.Prop</c> (<see cref="ColumnSelectorFactory.BoxedSelector"/>); the two
/// subquery forms below are <c>SqlFunc.Subqueryable</c> trees built from property names, so no SQL text
/// is assembled and the locale reaches the command as a bound parameter.
/// </summary>
internal static class SortExpressionFactory
{
    // The locale is read through a field on a constant holder: SqlSugar binds that shape as a parameter.
    // Its member name is distinctive so the bound parameter cannot collide with a filter on a field named value.
    private sealed class LocaleBox(string sortLocale)
    {
        public readonly string SortLocale = sortLocale;
    }

    private static readonly MethodInfo SubqueryableDefinition = typeof(SqlFunc)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(m => m.Name == nameof(SqlFunc.Subqueryable) && m.IsGenericMethodDefinition
            && m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 0);

    private static readonly ConcurrentDictionary<Type, MethodInfo> SubqueryableByType = new();
    private static readonly ConcurrentDictionary<(Type Sub, Type Entity), MethodInfo> WhereByType = new();
    private static readonly ConcurrentDictionary<(Type Sub, Type Result), MethodInfo> SelectByType = new();

    /// <summary>
    /// it =&gt; Subqueryable&lt;TTrans&gt;().Where(t =&gt; t.Fk == it.Id &amp;&amp; t.Locale == locale).Select(t =&gt; t.Field)
    /// </summary>
    public static LambdaExpression TranslatableSubquery(
        Type entityType, string idProperty, Type translationType,
        string fkProperty, string localeProperty, string fieldProperty, string locale)
    {
        var it = Expression.Parameter(entityType, "it");
        var t = Expression.Parameter(translationType, "t");
        var localeValue = Expression.Field(Expression.Constant(new LocaleBox(locale)), nameof(LocaleBox.SortLocale));
        var predicate = Expression.AndAlso(
            Eq(Expression.Property(t, fkProperty), Expression.Property(it, idProperty)),
            Expression.Equal(Expression.Property(t, localeProperty), localeValue));
        var select = SelectWhere(translationType, t, predicate, Expression.Property(t, fieldProperty));
        return Boxed(entityType, select, it);
    }

    /// <summary>
    /// A to-one path as nested subqueries, one per hop, innermost first:
    /// it =&gt; Sub&lt;T2&gt;().Where(x2 =&gt; x2.Id == Sub&lt;T1&gt;().Where(x1 =&gt; x1.Id == it.Fk0).Select(x1 =&gt; x1.Fk1)).Select(x2 =&gt; x2.Leaf)
    /// A <paramref name="translatedLeaf"/> replaces the last hop with the translation subquery of the target at
    /// one locale: Sub&lt;TTrans&gt;().Where(t =&gt; t.Fk == link &amp;&amp; t.Locale == locale).Select(t =&gt; t.Field).
    /// </summary>
    public static LambdaExpression RelationPath(
        Type entityType, IReadOnlyList<SortHop> hops, string leafProperty, TranslatedLeaf? translatedLeaf = null)
    {
        var it = Expression.Parameter(entityType, "it");
        Expression link = Expression.Property(it, hops[0].FkOnPrevious);
        for (var k = 0; k < hops.Count; k++)
        {
            var isLast = k == hops.Count - 1;
            if (isLast && translatedLeaf is not null)
            {
                link = TranslatedLeafStep(translatedLeaf, link);
                break;
            }
            var x = Expression.Parameter(hops[k].Target, "x" + (k + 1));
            var picked = isLast
                ? Expression.Property(x, leafProperty)
                : Expression.Property(x, hops[k + 1].FkOnPrevious);
            link = SelectWhere(hops[k].Target, x, Eq(Expression.Property(x, hops[k].IdProperty), link), picked);
        }
        return Boxed(entityType, link, it);
    }

    private static MethodCallExpression TranslatedLeafStep(TranslatedLeaf leaf, Expression link)
    {
        var t = Expression.Parameter(leaf.TranslationType, "t");
        var localeValue = Expression.Field(Expression.Constant(new LocaleBox(leaf.Locale)), nameof(LocaleBox.SortLocale));
        var predicate = Expression.AndAlso(
            Eq(Expression.Property(t, leaf.FkProperty), link),
            Expression.Equal(Expression.Property(t, leaf.LocaleProperty), localeValue));
        return SelectWhere(leaf.TranslationType, t, predicate, Expression.Property(t, leaf.FieldProperty));
    }

    // SqlFunc.Subqueryable<T>().Where(param => predicate).Select(param => picked)
    private static MethodCallExpression SelectWhere(Type type, ParameterExpression param, Expression predicate, Expression picked)
    {
        var sub = Expression.Call(SubqueryableOf(type));
        var where = Expression.Call(sub, SubWhere(sub.Type, type), Expression.Lambda(predicate, param));
        return Expression.Call(where, SubSelect(where.Type, picked.Type), Expression.Lambda(picked, param));
    }

    private static LambdaExpression Boxed(Type entityType, Expression body, ParameterExpression it) =>
        Expression.Lambda(typeof(Func<,>).MakeGenericType(entityType, typeof(object)), Expression.Convert(body, typeof(object)), it);

    // A nullable FK compares to a non-nullable PK through a lifted Convert.
    private static BinaryExpression Eq(Expression l, Expression r)
    {
        if (l.Type == r.Type) return Expression.Equal(l, r);
        if (Nullable.GetUnderlyingType(l.Type) == r.Type) return Expression.Equal(l, Expression.Convert(r, l.Type));
        if (Nullable.GetUnderlyingType(r.Type) == l.Type) return Expression.Equal(Expression.Convert(l, r.Type), r);
        throw new InvalidOperationException($"Cannot compare '{l.Type.Name}' with '{r.Type.Name}'.");
    }

    private static MethodInfo SubqueryableOf(Type type) =>
        SubqueryableByType.GetOrAdd(type, t => SubqueryableDefinition.MakeGenericMethod(t));

    private static MethodInfo SubWhere(Type subqueryType, Type entityType) =>
        WhereByType.GetOrAdd((subqueryType, entityType), k =>
            k.Sub.GetMethods().First(m => m.Name == "Where" && !m.IsGenericMethodDefinition
                && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == typeof(Func<,>).MakeGenericType(k.Entity, typeof(bool))));

    private static MethodInfo SubSelect(Type subqueryType, Type resultType) =>
        SelectByType.GetOrAdd((subqueryType, resultType), k =>
            k.Sub.GetMethods().First(m => m.Name == "Select" && m.IsGenericMethodDefinition
                && m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 1)
                .MakeGenericMethod(k.Result));
}
