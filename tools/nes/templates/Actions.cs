using System;
using System.Reflection;
using Retro.Modding;

var library = Assembly.LoadFrom(args[0]);
var type = library.GetType("Gameplay", throwOnError: true);
var modifier = (Modifier)Activator.CreateInstance(type, args[1]);
Console.WriteLine("Isolated calls. Both inputs per sample. Check every output.");
Console.WriteLine("Slot Entry Other IfDecreaseX IfIncreaseX");
foreach (var sample in args[2..])
{
    var values = Array.ConvertAll(sample.Split(','), int.Parse);
    var entry = new Position(values[1], values[2]);
    var other = new Position(values[3], values[4]);
    var decrease = modifier.ChooseAction(new ActionChoice(values[0], entry, other, HorizontalAction.DecreaseX));
    var increase = modifier.ChooseAction(new ActionChoice(values[0], entry, other, HorizontalAction.IncreaseX));
    Console.WriteLine($"{values[0]} {entry.X},{entry.Y} {other.X},{other.Y} {decrease} {increase}");
}
