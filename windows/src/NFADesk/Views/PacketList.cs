using Avalonia.Controls;
using NFADesk.Core;

namespace NFADesk.Views;

public sealed class PacketList : UserControl
{
    public PacketList(IEnumerable<FilingResult.Packet> packets, Action<string> openPath)
    {
        var list = RunParts.Stack(8);
        foreach (var packet in packets)
        {
            var open = RunParts.Button("Open", () => openPath(packet.Path));
            open.IsEnabled = !string.IsNullOrEmpty(packet.Path);
            var label = packet.Person == 1 ? "CLEO packet for your CLEO"
                : $"CLEO packet for responsible person {packet.Person}'s CLEO (they mail it)";
            list.Children.Add(RunParts.Right(RunParts.Text($"✉  {label}"), open));
            foreach (var missing in packet.Missing ?? [])
                list.Children.Add(RunParts.Text($"Not in the packet: {missing}", 12, color: RunParts.Orange));
        }
        Content = list;
    }
}
