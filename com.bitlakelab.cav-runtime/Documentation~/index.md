# CAV Runtime for Unity

AI models inside your game, on the player's own machine: characters that talk (`CavChat`), typed
decisions (`CavDecision`), embeddings, speech to text and text to speech.

1. Add **CAV Runtime** to an object and name a model of the catalog (`smollm-135m` to try).
2. Add **CAV Chat**, and write who the character is.
3. Call `Say(text)` from an input field and connect *On Text* to a label, or
   `await chat.AskAsync(text)`.

Import the *Talking NPC* sample from the Package Manager for a guard who talks and decides.
*Tools > CAV Runtime* checks the installation and builds model packs, which ship a model inside
the game.

Documentation: https://github.com/Bit-Lake-Lab/cav-unity#readme
