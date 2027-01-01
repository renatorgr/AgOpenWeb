// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.Threading;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// A close saves for a while. Pressed again meanwhile, or another field opened, a second close went on beside the first:
/// the first one cleared the field under it, and the operator was told that the field was not saved whole (the random
/// careless user, round 16 of 1 January 2027).
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore.Instance
public class FieldClosedTwiceTests
{
    private string _root = null!;
    private HostLoopDispatcher _loop = null!;
    private MainViewModel _vm = null!;
    private MainViewModelBuilder _b = null!;
    private readonly List<string> _told = new();

    private string Dir(string name) => Path.Combine(_root, name);

    [SetUp]
    public async Task SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "aow-closing-" + Guid.NewGuid().ToString("N"));
        foreach (var name in new[] { "North", "South", "West" })
            GeoJsonFieldService.Save(new Field
            {
                Name = name, DirectoryPath = Directory.CreateDirectory(Dir(name)).FullName,
                Origin = new Position { Latitude = 52, Longitude = 5 },
            }, tracks: null);
        _told.Clear();
        _loop = new HostLoopDispatcher();
        Task open = null!;
        await _loop.InvokeAsync(() =>
        {
            _vm = (_b = new MainViewModelBuilder { FieldService = new FieldService(), Dispatcher = _loop }).Build();
            _vm.FailureReported += _told.Add;
            open = _vm.OpenFieldAsync(Dir("North"), "North");
        });
        await open;
        Assert.That(_vm.ActiveField?.Name, Is.EqualTo("North"));
        _told.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        _loop.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private async Task All(params Func<Task>[] pressed)
    {
        Task all = null!;
        await _loop.InvokeAsync(() => all = Task.WhenAll(pressed.Select(p => p())));
        await all;
    }

    [Test]
    public async Task Close_pressed_twice_is_one_close()
    {
        await All(_vm.CloseFieldAsync, _vm.CloseFieldAsync);

        Assert.Multiple(() =>
        {
            Assert.That(_told, Is.Empty);
            Assert.That(_vm.ActiveField, Is.Null);
            Assert.That(_vm.State.UI.IsBusy, Is.False);
        });
    }

    /// <summary>A close that failed is not waited for: the field can still be closed, and another opened.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task After_a_close_that_failed_the_field_can_be_closed_or_another_opened(bool close)
    {
        bool fail = true;
        _b.GpsPipelineService.When(p => p.LoadContours(Arg.Any<List<List<Vec3>>>()))
            .Do(_ => { if (fail) throw new IOException("a step of the close that throws"); });
        try { await All(_vm.CloseFieldAsync); } catch (IOException) { fail = false; }
        Assert.That(fail, Is.False, "the first close failed");

        await All(close ? _vm.CloseFieldAsync : () => _vm.OpenFieldAsync(Dir("South"), "South")).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(_vm.ActiveField?.Name, Is.EqualTo(close ? null : "South"));
    }

    [Test]
    public async Task A_field_opened_while_the_last_one_is_being_closed_is_open()
    {
        await All(_vm.CloseFieldAsync, () => _vm.OpenFieldAsync(Dir("South"), "South"));

        Assert.That((_vm.ActiveField?.Name, _vm.IsFieldOpen), Is.EqualTo(("South", true)));
        Assert.That(_told, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Of_two_fields_opened_meanwhile_the_last_is_open(bool closePressed)
    {
        Func<Task>[] open = { () => _vm.OpenFieldAsync(Dir("South"), "South"), () => _vm.OpenFieldAsync(Dir("West"), "West") };
        await All(closePressed ? open.Prepend(_vm.CloseFieldAsync).ToArray() : open);

        Assert.That((_vm.ActiveField?.Name, _vm.IsFieldOpen), Is.EqualTo(("West", true)));
        Assert.That(_told, Is.Empty);
    }
}
