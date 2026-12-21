# pc-screens

Telas do PC: painel ao vivo nas duas telas USB do gabinete, num app .NET 11 WinForms com janela e bandeja (HID,
WinUSB e NVML por P/Invoke; único pacote é o `System.IO.Ports`).
- LCD 320×240 do water cooler ROG Ryujin III 360 (USB `0B05:1AA2`, firmware `AURJ2-S750-0108`): 6 interfaces ao vivo
  e 6 efeitos (GIF, sem números), mais os GIFs do dono.
- Tela USB 3,5" Turing Smart Screen rev A (USB `1A86:5722`, serial `USB35INCHIPSV2`, porta COM achada pelo VID/PID
  no registro): 320×480, girável (0/90/180/270), 15 interfaces (10 animadas), mais os GIFs do dono.
- Cada tela separa as interfaces em três seções: Status (números ao vivo), GIF (do dono) e Efeitos (animações
  embutidas).

## Comandos
- Rodar: `run.cmd` (publica Release em `.build\publish`, fecha o `PcScreens.exe` aberto, copia para `app\` e abre;
  build falhou, a versão aberta continua). No Git Bash: `MSYS_NO_PATHCONV=1 cmd /c ".\\run.cmd"` dentro da pasta.
- Diagnóstico: `run.cmd probe` (só lê o cooler), `run.cmd turing-probe` (HELLO e quadro de teste na tela 3,5"),
  `run.cmd watch` (fundo do slot 0 com "TESTE" e relatórios HID por 30 s), `run.cmd upload-trace <interface>` (uma
  gravação do fundo ou do GIF, imprimindo cada relatório HID; feche o app antes), `run.cmd preview <pasta>` (todas as
  interfaces em PNG, as do cooler também em GIF, as da USB em retrato e paisagem, sem tocar nas telas)
- Testes: `dotnet test PcScreens.slnx`
- Configuração, estado e log: `%LOCALAPPDATA%\PcScreens\settings.json`, `ryujin.json` e `pc-screens.log`; GIFs
  do dono em `%LOCALAPPDATA%\PcScreens\gifs` (`{hash}-{nome}.gif`, até 30 MB)

## Como funciona
- Sensores a cada 1 s: líquido e bomba pelo cooler (`99`), GPU por NVML, CPU por `GetSystemTimes` e por núcleo por
  `NtQuerySystemInformation` (classe 8), RAM por `GlobalMemoryStatusEx`.
- Ryujin: o fundo de cada interface (rótulos e cores) é um JPG no slot JPG de mesmo índice (0..5), gravado só quando
  o hash muda. Os valores são as 6 linhas de texto que o próprio painel desenha (`EC 60 00 02`), reenviadas só quando
  o texto ou a cor muda, no máximo a cada 4 s.
- Efeitos e GIFs: o GIF (320×240, sem entrelaçar, paleta única) vai uma vez para um slot GIF 10..15 (o Armoury Crate
  usa 0..9) e toca sozinho: `5D 00 01 10 01 <slot> 05` + `51 10 01 <slot>`; o `D0` confere `10 01 <slot>`. Hash e
  última exibição de cada slot em `ryujin.json` (`GifSlotHashes`, `GifSlotShown`); cheio, troca o exibido há mais
  tempo. Efeito sai igual byte a byte em toda execução; GIF do dono é recortado para 320×240 e perde quadros até
  caber em 600 KB (maior GIF já visto tocando). `upload-trace` usa o slot 15.
- Sequência que liga a tela: `5D` (lista) → `60 00 01 10 <slot>` (fundo) → linhas → `51 1F`. Sem o `5D`, o `51 1F`
  responde status `02` e a tela não troca. A cada 15 s confere a tela (`D0`) e reaplica se outro programa trocou.
- Gravação: arquivo em exibição não aceita escrita (`7F` responde `02`), então a tela passa antes para o relógio
  embutido (`11`, `5D …08`, `51 08`). Falha fecha a sessão com `73 FF` e pausa o Ryujin até a interface ser escolhida
  de novo: nunca repete sozinha.
- Turing: 115200 baud com RTS/CTS, imagem RGB565; o cabo leva ~125 KB/s (quadro inteiro ~2,6 s). Cada interface tem
  seu fps (1 nas paradas, 6–8 nas animadas) e só vão os blocos de 16 px que mudaram; os testes barram interface que
  passe do cabo, inclusive com tudo a 100%. Cada comando de região vai numa escrita própria e os pixels em pedaços de
  8 larguras de tela, como no driver de referência: juntar comando e pixels de regiões diferentes numa escrita fez a
  tela parar ("device not functioning") em minutos.
- Janela: seção (Status · GIF · Efeitos; na GIF, "Adicionar GIF…" e "Remover GIF"), interface, brilho, altura dos
  números (Ryujin), rotação (USB) e liga/desliga por tela; fechar esconde na bandeja; "Iniciar com o Windows" grava `PcScreens` com `--hidden` no HKCU Run. "Devolver ao Armoury Crate" volta à
  tela que estava antes (guardada em `ryujin.json`).

## Restrições
- Protocolo do Ryujin vem de engenharia reversa da comunidade (zaclanzon/ryujin-iii-lcd-linux, `docs/protocol.md`);
  o da Turing, de mathoudebine/turing-smart-screen-python (GPL-3, lido só como referência). Não varrer ids de
  comando: o HAL do cooler tem `FormatDisk`.
- Nunca escrever duty de bomba ou ventoinha (`1A`, `9A`): fica com o Armoury Crate.
- No status da tela (`DC`/`5C`), só o byte 7 é brilho; o byte 12 (`1E`) é do standby.
- Não se sabe se o firmware grava o texto `60` na flash; por isso as escritas são escassas.
- Temperatura da CPU exige driver de kernel (a X670E-F não expõe por WMI/ACPI); fora até o dono decidir.
- As outras portas COM do PC são de outros aparelhos: nada abre porta serial que não seja a da Turing.
