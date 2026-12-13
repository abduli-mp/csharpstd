export default function Home() {
  return (
    <div className="w-[90%] sm:w-[80%] md:max-w-[70%] lg:max-w-[60%] min-h-[calc(100dvh-80px)] mx-auto pt-16 sm:pt-28 lg:pt-50 pb-10 flex flex-col gap-6 sm:gap-8 lg:gap-10">
      <h1 className="text-2xl sm:text-3xl font-[700] text-accent">C#Studio</h1>
      <p className="text-base">
        A small C# editor for Linux and Windows. It's built with Avalonia and
        Roslyn, and I started it because the big IDEs are slow on my laptop and
        too many forced AI agents on the big 3 which affected performance on low
        end laptop.
      </p>

      <p className="text-sm text-muted">
        (The Site is way too minimalistic for reason)
      </p>

      <a
        href="/download"
        className="underline underline-offset-9 hover:text-accent"
      >
        / Download for linux
      </a>
    </div>
  );
}
