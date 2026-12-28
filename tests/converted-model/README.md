# A converted model, for the tests

`repository/` is what CavChat 0.1.3's Model converter writes: the CAVS DB repository of a model named
`tiny-stories`, 1 MB. It writes small stories badly; it is here to test packs of converted models.

The model is `stories260K` of [karpathy/tinyllamas](https://huggingface.co/karpathy/tinyllamas)
(revision `0bd21da7698eaf29a0d7de3992de8a46ef624add`), under the MIT licence ([LICENSE](LICENSE), of its author's llama2.c). It was made with the
program inside CavChat:

```sh
cavs-mesh import stories260K.bin --tokenizer tok512.bin --into repository --name tiny-stories --type keep
```
