from uuid import uuid4

from app.service import Product, Recommendation


def test_store_api_catalog_contract_is_accepted_by_recommender() -> None:
    store_product = {
        "id": str(uuid4()),
        "name": "Linen Table Runner",
        "description": "A soft, durable table runner.",
        "categoryId": str(uuid4()),
        "category": "Kitchen",
        "priceMinor": 2899,
        "stock": 12,
        "imageUrl": "https://images.unsplash.com/photo-1",
    }

    product = Product.model_validate(store_product)

    assert product.model_dump(mode="json", by_alias=True) == store_product


def test_recommendation_contract_keeps_product_and_reason_together() -> None:
    product = Product(
        id=uuid4(),
        name="Linen Table Runner",
        description="A soft, durable table runner.",
        categoryId=uuid4(),
        category="Kitchen",
        priceMinor=2899,
        stock=12,
        imageUrl="https://images.unsplash.com/photo-1",
    )

    recommendation = Recommendation(product=product, reason="Similar category", score=0.91)
    payload = recommendation.model_dump(mode="json", by_alias=True)

    assert set(payload) == {"product", "reason", "score"}
    assert payload["reason"] == "Similar category"
    assert payload["product"]["priceMinor"] == 2899
