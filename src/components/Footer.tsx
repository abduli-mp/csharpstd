import { SiBuymeacoffee } from "react-icons/si";

export default function Footer() {
  return (
    <div className="flex flex-col items-center gap-2 sm:flex-row sm:justify-between px-4 sm:px-6 lg:px-10 py-4 text-sm sm:text-base text-center sm:text-left">
      <p className="flex align-center gap-1">
        Support
        <a
          href="https://buymeacoffee.com/abduli_mp"
          className="underline underline-offset-9 hover:text-accent flex"
          target="_blank"
        >
          <SiBuymeacoffee /> dev
        </a>
      </p>
      <p className="flex flex-wrap justify-center sm:justify-end align-center gap-1">
        made with <span className="text-accent">❤︎</span>⁠by
        <a
          href="https://github.com/abduli-mp"
          className="underline underline-offset-9 hover:text-accent"
          target="_blank"
        >
          Abduli-mp
        </a>
      </p>
    </div>
  );
}
