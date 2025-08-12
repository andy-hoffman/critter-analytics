using System;
using System.Threading.Channels;

var channel = Channel.CreateBounded<int>(new BoundedChannelOptions(5)
{
    FullMode = BoundedChannelFullMode.DropWrite
});

int added = 0;
int dropped = 0;

for (int i = 0; i < 7; i++)
{
    if (channel.Writer.TryWrite(i))
    {
        added++;
        Console.WriteLine($"Added item {i}");
    }
    else
    {
        dropped++;
        Console.WriteLine($"Dropped item {i}");
    }
}

Console.WriteLine($"Total added: {added}");
Console.WriteLine($"Total dropped: {dropped}");
Console.WriteLine($"Channel count: {channel.Reader.Count}");