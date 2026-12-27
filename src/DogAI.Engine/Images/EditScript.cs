using System.Globalization;
using System.Text.Json.Nodes;
using DogAI.Core.Images;
using DogAI.Engine.Video;

namespace DogAI.Engine.Images;

/// <summary>
/// The script a picture is changed with by a Krea 2 checkpoint and an editing LoRA (M45 step 5). The engine's plain request
/// makes the change but redraws the whole picture; this is its own <c>krea2-turbo-identity-edit.dgl</c> with DOG.ai's
/// inputs, as the trial counted it: the picture brought to the result's size and read by the VAE, a second copy of at most
/// 768 pixels for the text encoder's eyes, and <c>force_ref_timestep_zero = false</c>.
/// <para>
/// <b>Nothing typed is ever in the text</b>, as in <see cref="SoundScript"/>: the picture and the words go beside it as
/// inputs. The files' paths cannot (the engine takes them only as literals); they are escaped, and one that could end the
/// string is refused. <c>metadata = ""</c> always, or the engine writes the whole script into the picture. A test pins the
/// text whole.
/// </para>
/// </summary>
public static class EditScript
{
    /// <summary>The name the script gives the finished picture back under.</summary>
    public const string PictureName = "picture";

    /// <summary>What stands before the words: where the engine puts what the text encoder sees of the picture. Not a word of the prompt.</summary>
    public const string Subject = "<image:subject>";

    /// <summary>The script's text for a request.</summary>
    public static string Source(ImageModel model, EditRequest request, long seed)
    {
        var way = EditWays.Krea2;
        var lora = request.Lora ?? throw new ImageEngineException(string.Join(" ", way.Problems(request)));
        var loraPath = Path.Combine(model.LoraFolder ?? "", lora.Path.Replace('/', Path.DirectorySeparatorChar));
        var (width, height, picked) = (N(request.Width), N(request.Height), N(seed));
        var encode = request.Format == ImageFormat.Png ? "format = \"png\"" : $"format = \"{SdApi.FormatName(request.Format)}\", quality = {N(request.Quality ?? PictureFormat.Quality)}";
        return $$"""
            fn positive_extent(value) {
                return -math::min(-1, -math::round(value))
            }

            fn prepare_vision(image, longest_side) {
                shape = tensor::shape(image)
                long_edge = shape[0] + shape[1] - math::min(shape[0], shape[1])
                scale = math::min(longest_side, long_edge) / long_edge
                size = [positive_extent(shape[0] * scale), positive_extent(shape[1] * scale)]
                return tensor::interpolate(image, size = size, mode = "bilinear", antialias = true)
            }

            fn encode_reference(image, vae, rng, width, height) {
                shape = tensor::shape(image)
                crop_width = math::min(shape[0], positive_extent(shape[1] * width / height))
                crop_height = math::min(shape[1], positive_extent(shape[0] * height / width))
                x = math::floor((shape[0] - crop_width) / 2)
                y = math::floor((shape[1] - crop_height) / 2)
                cropped = tensor::crop(image, axes = [0, 1], start = [x, y], size = [crop_width, crop_height])
                pixels = tensor::interpolate(cropped, size = [width, height], mode = "bicubic", antialias = true)
                return vae_to_dit_latents(vae, vae_encode(vae, tensor::clamp(pixels, 0.0, 1.0), rng = rng))
            }

            fn main(ref0, words) {
                references = map([ref0], process = decoded)
                base_model = load_dit({{Literal(model.CheckpointPath)}}, family = "krea2")
                model = apply_lora(base_model, load_lora({{Literal(loraPath)}}), weight = {{SoundScript.Strength(lora.Strength)}}, mode = "forward")
                text = load_text_encoder({{Literal(model.TextEncoderPath ?? "")}}, family = "krea2", vision_path = {{Literal(model.VisionPath ?? "")}})
                vae = load_vae({{Literal(model.VaePath ?? "")}}, family = "krea2")
                encode_rng = make_rng("cuda", seed = {{picked}})
                reference_latents = map(references, process = encode_reference, vae = vae, rng = encode_rng, width = {{width}}, height = {{height}})
                vision_images = map(references, process = prepare_vision, longest_side = 768)
                condition = encode_prompt(text, words, width = {{width}}, height = {{height}}, image_bindings = {subject = vision_images[-1]})
                predict = predictor(model, condition, ref_latents = reference_latents, ref_index_mode = "increase", force_ref_timestep_zero = false)
                base = tensor::zeros(latent_shape(vae, width = {{width}}, height = {{height}}))
                sigmas = make_sigmas(predict, latent = base, steps = {{N(way.Sampling.Steps)}}, scheduler = "{{way.Sampling.Scheduler}}")
                rng = make_rng("cuda", seed = {{picked}})
                start = add_noise(predict, base, tensor::randn_like(base, rng = rng), sigma = sigmas[0])
                latent = sample(start, sigmas, predict = predict, method = "{{way.Sampling.Sampler}}", rng = rng)
                return {picture = image::encode(vae_decode(vae, dit_to_vae_latents(vae, latent)), {{encode}}, metadata = "")}
            }

            fn decoded(data) {
                return image::to_f32(image::decode(data), channels = 3)
            }

            """.ReplaceLineEndings("\n");
    }

    /// <summary>What goes beside the text: the picture as bytes, the words as a string.</summary>
    public static JsonObject Inputs(EditRequest request) => new()
    {
        ["ref0"] = new JsonObject { ["type"] = "bytes", ["value"] = Convert.ToBase64String(request.Sources[0]) },
        ["words"] = new JsonObject { ["type"] = "string", ["value"] = Subject + request.Instruction },
    };

    /// <summary>The whole request body for <c>POST dgl/jobs</c>.</summary>
    public static JsonObject Body(ImageModel model, EditRequest request, long seed) => new()
    {
        ["source"] = Source(model, request, seed),
        ["inputs"] = Inputs(request),
    };

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Literal(string path) => SoundScript.PathLiteral(path)
        ?? throw new ImageEngineException("The name of a model’s or a LoRA’s file holds a character DOG.ai can’t pass on to the picture engine. Rename the file, then try again.");
}
