#:property PublishAot=false
// Never ends, like a test that hangs.
Console.WriteLine("waiting");
await Task.Delay(-1);
