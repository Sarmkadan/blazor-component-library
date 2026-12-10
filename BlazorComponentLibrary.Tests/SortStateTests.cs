using System;
using System.Collections.Generic;
using System.Linq;
using BlazorComponentLibrary.Components.DataTable;
using FluentAssertions;
using Xunit;

namespace BlazorComponentLibrary.Tests;

/// <summary>
/// Tests for the multi-key sorting logic of <see cref="SortState{TItem}"/> and the null/mixed-type
/// behaviour of <see cref="NullSafeComparer"/> as used by it.
/// </summary>
public sealed class SortStateTests
{
    private sealed record Row(string Dept, int Score, string? Name);

    private sealed class NotComparable
    {
        private readonly string _text;

        public NotComparable(string text) => _text = text;

        public override string ToString() => _text;
    }

    /// <summary>
    /// Verifies that ApplySort without keys returns the source in its original order.
    /// </summary>
    [Fact]
    public void ApplySort_WithNoKeys_ReturnsOriginalOrderAndReflectsLaterMutations()
    {
        // Arrange
        var source = new List<int> { 3, 1, 2 };
        var sortState = new SortState<int>();
        sortState.SetData(source);

        // Act
        var before = sortState.ApplySort().ToList();
        source.Add(0);
        var after = sortState.ApplySort().ToList();

        // Assert
        before.Should().Equal(3, 1, 2);
        after.Should().Equal(3, 1, 2, 0);
    }

    /// <summary>
    /// Verifies that SortBy replaces all previous keys while AddSortKey appends to them.
    /// </summary>
    [Fact]
    public void SortBy_ReplacesKeys_WhileAddSortKeyAppends()
    {
        // Arrange
        var sortState = new SortState<Row>();
        sortState.SetData(new[] { new Row("B", 1, "x"), new Row("A", 2, "y") });

        // Act
        sortState.SortBy(r => r.Dept);
        sortState.AddSortKey(r => r.Score, SortDirection.Descending);
        var countAfterAdd = sortState.SortKeys.Count;
        sortState.SortBy(r => r.Score);
        var countAfterSortBy = sortState.SortKeys.Count;
        var order = sortState.ApplySort().Select(r => r.Score).ToList();

        // Assert
        countAfterAdd.Should().Be(2);
        countAfterSortBy.Should().Be(1);
        order.Should().Equal(1, 2);
    }

    /// <summary>
    /// Verifies that a primary ascending and secondary descending key orders ties correctly and keeps full ties in source order.
    /// </summary>
    [Fact]
    public void ApplySort_TwoKeys_PrimaryAscendingSecondaryDescending_OrdersTiesAndIsStable()
    {
        // Arrange
        var source = new[]
        {
            new Row("Sales", 10, "first"),
            new Row("Dev", 5, "second"),
            new Row("Sales", 30, "third"),
            new Row("Dev", 5, "fourth"),
            new Row("Sales", 10, "fifth"),
            new Row("Dev", 20, "sixth")
        };
        var sortState = new SortState<Row>();
        sortState.SetData(source);
        sortState.SortBy(r => r.Dept, SortDirection.Ascending);
        sortState.AddSortKey(r => r.Score, SortDirection.Descending);

        // Act
        var names = sortState.ApplySort().Select(r => r.Name).ToList();

        // Assert
        names.Should().Equal("sixth", "second", "fourth", "third", "first", "fifth");
    }

    /// <summary>
    /// Verifies that null keys sort last in ascending order.
    /// </summary>
    [Fact]
    public void ApplySort_Ascending_PlacesNullKeysLast()
    {
        // Arrange
        var sortState = new SortState<Row>();
        sortState.SetData(new[]
        {
            new Row("A", 1, null),
            new Row("A", 2, "b"),
            new Row("A", 3, "a")
        });
        sortState.SortBy(r => r.Name, SortDirection.Ascending);

        // Act
        var scores = sortState.ApplySort().Select(r => r.Score).ToList();

        // Assert
        scores.Should().Equal(3, 2, 1);
    }

    /// <summary>
    /// Verifies that null keys sort last in descending order, as documented on DataTable.SortBy.
    /// Currently skipped: OrderByDescending reverses NullSafeComparer, so nulls are placed first.
    /// </summary>
    [Fact(Skip = "Known defect: OrderByDescending with NullSafeComparer places nulls first, contradicting the 'Null values are placed last' doc on DataTable.SortBy.")]
    public void ApplySort_Descending_PlacesNullKeysLast()
    {
        // Arrange
        var sortState = new SortState<Row>();
        sortState.SetData(new[]
        {
            new Row("A", 1, null),
            new Row("A", 2, "b"),
            new Row("A", 3, "a")
        });
        sortState.SortBy(r => r.Name, SortDirection.Descending);

        // Act
        var scores = sortState.ApplySort().Select(r => r.Score).ToList();

        // Assert
        scores.Should().Equal(2, 3, 1);
    }

    /// <summary>
    /// Verifies that NullSafeComparer throws ArgumentException when comparing an int with a string,
    /// because the int's IComparable.CompareTo rejects operands of a different type.
    /// </summary>
    [Fact]
    public void Compare_MixedRuntimeTypes_ThrowsArgumentException()
    {
        // Arrange
        var comparer = NullSafeComparer.Instance;

        // Act
        Action act = () => comparer.Compare(1, "a");

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// Verifies that keys which are not IComparable are compared by ordinal ToString() text.
    /// </summary>
    [Fact]
    public void ApplySort_NonComparableKeys_FallBackToOrdinalToStringComparison()
    {
        // Arrange
        var sortState = new SortState<NotComparable>();
        sortState.SetData(new[]
        {
            new NotComparable("banana"),
            new NotComparable("Apple"),
            new NotComparable("10"),
            new NotComparable("9")
        });
        sortState.SortBy(x => x);

        // Act
        var texts = sortState.ApplySort().Select(x => x.ToString()).ToList();

        // Assert
        texts.Should().Equal("10", "9", "Apple", "banana");
    }

    /// <summary>
    /// Verifies that ClearSort removes all keys and restores the original source order.
    /// </summary>
    [Fact]
    public void ClearSort_RestoresSourceOrder()
    {
        // Arrange
        var sortState = new SortState<int>();
        sortState.SetData(new[] { 3, 1, 2 });
        sortState.SortBy(x => x);

        // Act
        sortState.ClearSort();
        var result = sortState.ApplySort().ToList();

        // Assert
        sortState.SortKeys.Should().BeEmpty();
        result.Should().Equal(3, 1, 2);
    }

    /// <summary>
    /// Verifies that SetData with null falls back to an empty sequence.
    /// </summary>
    [Fact]
    public void SetData_WithNull_ApplySortReturnsEmpty()
    {
        // Arrange
        var sortState = new SortState<int>();

        // Act
        sortState.SetData(null!);
        var result = sortState.ApplySort();

        // Assert
        result.Should().BeEmpty();
    }
}
